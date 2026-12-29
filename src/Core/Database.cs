using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Locus.Core
{
    /// <summary>A problem with the database. The app handles it like every other file problem.</summary>
    public sealed class DatabaseException : IOException
    {
        /// <summary>The file itself is broken, so trying again won't help.</summary>
        public bool IsDamage { get; private set; }

        public DatabaseException(string message, bool isDamage = false) : base(message) { IsDamage = isDamage; }
    }

    /// <summary>
    /// One connection to an SQLite file, through the SQLite that is part of Windows. Windows 10 LTSC 2021 has version 3.29,
    /// so newer SQL such as RETURNING and STRICT won't work. Use it from one thread at a time.
    /// </summary>
    sealed class Database : IDisposable
    {
        private const int Ok = 0, Busy = 5, Locked = 6, ReadOnly = 8, Corrupt = 11, Full = 13, CantOpen = 14, NotADatabase = 26;
        private const int RowReady = 100, Done = 101;
        private const int OpenReadWrite = 2, OpenCreate = 4, OpenWithoutMutex = 0x8000;
        private const int NullType = 5;

        private static readonly IntPtr CopyText = new IntPtr(-1);

        private readonly Dictionary<string, IntPtr> statements = new Dictionary<string, IntPtr>();
        private IntPtr handle;

        /// <summary>Opens the file, or creates it when it doesn't exist.</summary>
        public Database(string file)
        {
            var result = sqlite3_open_v2(Utf8(file), out handle, OpenReadWrite | OpenCreate | OpenWithoutMutex, IntPtr.Zero);
            try
            {
                Check(result);
                sqlite3_busy_timeout(handle, 1000); // Another program can be reading the file.
                // Projects and tasks are in memory anyway, so a big cache would only cost memory. TRUNCATE is as safe as the
                // default journal and faster, because it doesn't create and delete a file for each save.
                RunScript("PRAGMA foreign_keys = ON; PRAGMA synchronous = FULL; PRAGMA journal_mode = TRUNCATE;"
                    + "PRAGMA temp_store = MEMORY; PRAGMA cache_size = -512;");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            foreach (var statement in statements.Values) sqlite3_finalize(statement);
            statements.Clear();
            if (handle != IntPtr.Zero) sqlite3_close(handle);
            handle = IntPtr.Zero;
        }

        /// <summary>Runs several statements, without values.</summary>
        public void RunScript(string sql) { Check(sqlite3_exec(handle, Utf8(sql), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero)); }

        /// <summary>Runs one statement. Each "?" gets the next value: null, a string, a bool or a whole number.</summary>
        public void Run(string sql, params object[] values) { Read(sql, null, values); }

        /// <summary>Calls <paramref name="each"/> for every row of the result.</summary>
        public void Read(string sql, Action<Row> each, params object[] values)
        {
            var statement = Prepare(sql);
            try
            {
                for (var i = 0; i < values.Length; i++) Bind(statement, i + 1, values[i]);
                int result;
                while ((result = sqlite3_step(statement)) == RowReady)
                    if (each != null) each(new Row(statement));
                if (result != Done) throw Problem(result);
            }
            finally
            {
                sqlite3_reset(statement); // Otherwise it would keep the file locked.
                sqlite3_clear_bindings(statement);
            }
        }

        public long ReadNumber(string sql)
        {
            var number = 0L;
            Read(sql, row => number = row.Number(0));
            return number;
        }

        /// <summary>Saves everything that the action writes, or nothing.</summary>
        public void InTransaction(Action action)
        {
            Run("BEGIN IMMEDIATE");
            try
            {
                action();
                Run("COMMIT");
            }
            catch
            {
                try { Run("ROLLBACK"); }
                catch (DatabaseException) { } // After some errors, SQLite has already done it.
                throw;
            }
        }

        /// <summary>Preparing takes longer than running, so each statement is prepared once.</summary>
        private IntPtr Prepare(string sql)
        {
            IntPtr statement;
            if (statements.TryGetValue(sql, out statement)) return statement;
            Check(sqlite3_prepare16_v2(handle, sql, -1, out statement, IntPtr.Zero));
            statements.Add(sql, statement);
            return statement;
        }

        private void Bind(IntPtr statement, int index, object value)
        {
            var text = value as string;
            if (value == null) Check(sqlite3_bind_null(statement, index));
            else if (text != null)
            {
                var bytes = Utf8(text);
                Check(sqlite3_bind_text(statement, index, bytes, bytes.Length - 1, CopyText));
            }
            else Check(sqlite3_bind_int64(statement, index, Convert.ToInt64(value)));
        }

        private void Check(int result) { if (result != Ok) throw Problem(result); }

        private DatabaseException Problem(int result)
        {
            switch (result & 0xFF) // The rest is detail.
            {
                case Busy:
                case Locked: return new DatabaseException("Another program is using locus.db.");
                case ReadOnly: return new DatabaseException("Locus isn't allowed to change locus.db.");
                case Full: return new DatabaseException("The disk is full.");
                case CantOpen: return new DatabaseException("Locus can't open locus.db.");
            }
            var detail = handle == IntPtr.Zero ? "" : Marshal.PtrToStringUni(sqlite3_errmsg16(handle));
            return new DatabaseException("Database problem " + result + ": " + detail, result == NotADatabase || (result & 0xFF) == Corrupt);
        }

        /// <summary>With the zero at the end that C code expects.</summary>
        private static byte[] Utf8(string text) { return Encoding.UTF8.GetBytes(text + "\0"); }

        /// <summary>The current row of a result. Columns count from 0.</summary>
        public struct Row
        {
            private readonly IntPtr statement;

            internal Row(IntPtr statement) { this.statement = statement; }

            public bool IsNull(int column) { return sqlite3_column_type(statement, column) == NullType; }

            public long Number(int column) { return sqlite3_column_int64(statement, column); }

            public bool Flag(int column) { return Number(column) != 0; }

            public string Text(int column)
            {
                var text = sqlite3_column_text16(statement, column);
                return text == IntPtr.Zero ? null : Marshal.PtrToStringUni(text, sqlite3_column_bytes16(statement, column) / 2);
            }
        }

        // ---- SQLite. Only the copy in the Windows folder is loaded, never one next to the exe. ----

        private const string Library = "winsqlite3.dll";

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int sqlite3_open_v2(byte[] file, out IntPtr database, int flags, IntPtr vfs);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int sqlite3_close(IntPtr database);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int sqlite3_busy_timeout(IntPtr database, int milliseconds);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr sqlite3_errmsg16(IntPtr database);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int sqlite3_exec(IntPtr database, byte[] sql, IntPtr callback, IntPtr argument, IntPtr error);

        [DllImport(Library, CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int sqlite3_prepare16_v2(IntPtr database, string sql, int bytes, out IntPtr statement, IntPtr tail);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int sqlite3_bind_null(IntPtr statement, int index);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int sqlite3_bind_int64(IntPtr statement, int index, long value);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int sqlite3_bind_text(IntPtr statement, int index, byte[] text, int bytes, IntPtr destructor);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int sqlite3_step(IntPtr statement);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int sqlite3_reset(IntPtr statement);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int sqlite3_clear_bindings(IntPtr statement);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int sqlite3_finalize(IntPtr statement);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int sqlite3_column_type(IntPtr statement, int column);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern long sqlite3_column_int64(IntPtr statement, int column);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr sqlite3_column_text16(IntPtr statement, int column);

        [DllImport(Library), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int sqlite3_column_bytes16(IntPtr statement, int column);
    }
}
