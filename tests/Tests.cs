using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Locus.Core;
using Locus.Setup;
using Microsoft.Win32;

/// <summary>Runs every public static method below as a test.</summary>
static class Tests
{
    static DateTime now = new DateTime(2026, 1, 10, 9, 0, 0, DateTimeKind.Utc);

    static int Main()
    {
        var failed = 0;
        var tests = typeof(Tests).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly);
        foreach (var test in tests)
        {
            try { test.Invoke(null, null); }
            catch (TargetInvocationException e)
            {
                failed++;
                Console.WriteLine("FAIL " + test.Name + ": " + e.InnerException);
            }
        }
        Console.WriteLine("{0} of {1} tests passed", tests.Length - failed, tests.Length);
        return failed == 0 ? 0 : 1;
    }

    // ---- Capture text ----

    public static void Parse_reads_project_and_tags()
    {
        var c = CaptureParser.Parse("  Fix login @Locus bug #Urgent, #web #urgent ");
        Equal("Fix login bug", c.Title);
        Equal("Locus", c.Project);
        Equal("urgent web", string.Join(" ", c.Tags));
    }

    public static void Parse_leaves_ordinary_text_alone()
    {
        const string text = "Learn C# mail me@mail.com issue #42 meet @ noon # @!";
        var c = CaptureParser.Parse(text);
        Equal(text, c.Title);
        Equal(null, c.Project);
        Equal(0, c.Tags.Count);
    }

    public static void Parse_keeps_second_project_in_title()
    {
        var c = CaptureParser.Parse("Move @one to @two");
        Equal("one", c.Project);
        Equal("Move to @two", c.Title);
    }

    public static void Parse_handles_empty_input()
    {
        Equal("", CaptureParser.Parse(null).Title);
        Equal("", CaptureParser.Parse("   ").Title);
    }

    // ---- Suggestions ----

    static string Suggest(Workspace w, string text)
    {
        var caret = text.IndexOf('|');
        var completion = Completion.At(w, text.Remove(caret, 1), caret);
        return completion == null ? null : string.Join(",", completion.Items.Select(i => i.Name + (i.Detail == null ? "" : "*")));
    }

    public static void Suggestions_follow_the_cursor()
    {
        var w = New();
        w.AddProject("Client A");
        Add(w, "x #urgent");
        Equal("Client A,cl*", Suggest(w, "Send @cl| now"));
        Equal("Client A", Suggest(w, "@|"));
        Equal("Client A", Suggest(w, "Send @client-a|"));
        Equal("urgent,urg*", Suggest(w, "Send #urg|"));
        Equal("urgent", Suggest(w, "Send #Urgent|"));
        Equal("new*", Suggest(w, "Send @new|"));
        Equal(null, Suggest(w, "Send| @cl"));
        Equal(null, Suggest(w, "Send |@cl"));
        Equal(null, Suggest(w, "Send @cl |"));
        Equal(null, Suggest(w, "Send @cl,|"));
        Equal(null, Suggest(w, "@one and @cl|"));
        Equal(null, Suggest(w, "issue #42|"));
        Equal(null, Suggest(w, "|"));
    }

    public static void Exact_project_is_suggested_before_a_recent_one()
    {
        var w = New();
        w.AddProject("Lo");
        now = now.AddMinutes(1);
        w.AddProject("Locus");
        Equal("Lo,Locus", Suggest(w, "@lo|"));
    }

    public static void Choosing_a_suggestion_fills_in_the_word()
    {
        var w = New();
        w.AddProject("Client A");
        int caret;
        var completion = Completion.At(w, "Send @cl now", 8);
        Equal("Send @client-a now", completion.Apply(completion.Items[0], out caret));
        Equal("Send @client-a ".Length, caret);
        Equal(false, completion.Items[0].AlreadyTyped);
        Equal(true, completion.Items[1].AlreadyTyped);
    }

    // ---- Projects ----

    public static void Capture_reuses_project_by_typed_form()
    {
        var w = New();
        var project = w.AddProject("Client A");
        Equal(project.Id, Add(w, "Invoice @client-a").ProjectId);
        Equal(1, w.Document.Projects.Count);
    }

    public static void Capture_creates_project_with_its_own_color()
    {
        var w = New();
        Add(w, "One @alpha");
        Add(w, "Two @beta");
        Equal(2, w.Document.Projects.Select(p => p.Color).Distinct().Count());
    }

    public static void Capture_brings_back_archived_project()
    {
        var w = New();
        var project = w.AddProject("Home");
        w.SetArchived(project, true);
        Equal(0, w.ActiveProjects.Count());
        Add(w, "Paint @home");
        Equal(1, w.ActiveProjects.Count());
    }

    public static void Capture_without_title_changes_nothing()
    {
        var w = New();
        Equal(null, Add(w, "@home #tag"));
        Equal(0, w.Document.Projects.Count);
    }

    public static void Duplicate_project_names_are_refused()
    {
        var w = New();
        var home = w.AddProject("Home");
        var work = w.AddProject("Work");
        Throws<ArgumentException>(() => w.AddProject(" home "));
        Throws<ArgumentException>(() => w.RenameProject(work, "HOME"));
        w.RenameProject(home, "home");
        Equal("home", home.Name);
    }

    public static void Suggestions_put_close_then_recent_matches_first()
    {
        var w = New();
        foreach (var name in new[] { "Locus", "Logo", "Client Lobby", "Hello", "Home" })
        {
            w.AddProject(name);
            now = now.AddMinutes(1);
        }
        Equal("Logo,Locus,Client Lobby,Hello", string.Join(",", w.SuggestProjects("lo").Select(p => p.Name)));
        Equal("Locus", w.SuggestProjects("lcs").Single().Name);
        Equal(5, w.SuggestProjects("").Count);
        Equal(0, w.SuggestProjects("xyz").Count);
    }

    public static void Projects_can_be_reordered()
    {
        var w = New();
        var a = w.AddProject("A");
        w.AddProject("B");
        var c = w.AddProject("C");
        w.MoveProject(c, a);
        w.MoveProject(a, null);
        Equal("C,B,A", string.Join(",", w.ActiveProjects.Select(p => p.Name)));
    }

    public static void Names_typed_the_same_way_are_refused()
    {
        var w = New();
        w.AddProject("C#");
        Throws<ArgumentException>(() => w.AddProject("C++"));
        Throws<ArgumentException>(() => w.AddProject("!!"));
        var client = w.AddProject("client-a");
        w.RenameProject(client, "Client A");
        Equal("Client A", client.Name);
    }

    public static void Number_is_a_project_only_when_one_has_that_name()
    {
        var w = New();
        Equal(null, w.Parse("Plan @2027").Project);
        w.AddProject("2027");
        Equal("2027", w.Parse("Plan @2027").Project);
        Equal("2027", Suggest(w, "Plan @20|").Split(',')[0]);
    }

    public static void Number_is_a_tag_only_when_one_has_that_name()
    {
        var w = New();
        Equal("Fix #42", w.Parse("Fix #42").Title);
        w.Add(new Capture { Title = "Plan", Tags = new[] { "42" }.ToList() });
        Equal("42", w.Parse("Fix #42").Tags.Single());
        Equal("42", Suggest(w, "Fix #4|"));
        Equal(null, w.Parse("Meet @42").Project);
    }

    public static void Only_empty_projects_can_be_deleted()
    {
        var w = New();
        var task = Add(w, "Task @home");
        var home = w.ProjectOf(task);
        Throws<ArgumentException>(() => w.DeleteProject(home));
        var index = w.DeleteTask(task);
        w.DeleteProject(home);
        w.RestoreTask(task, index);
        Equal(null, task.ProjectId);
        Equal(1, w.Search("task").Count);
    }

    // ---- Board ----

    public static void Task_added_on_a_board_uses_its_project_and_column()
    {
        var w = New();
        var home = w.AddProject("Home");
        w.SetArchived(home, true);
        w.Add(w.Parse("Paint"), home, Status.Doing);
        Equal("Paint", Titles(w, home, Status.Doing));
        Equal(false, home.Archived);
        w.Add(w.Parse("Code @work"), home, Status.Todo);
        Equal("Code", Titles(w, w.FindProject("work"), Status.Todo));
    }

    public static void Open_tags_skip_finished_and_archived_work()
    {
        var w = New();
        Add(w, "One #a");
        w.MoveTask(Add(w, "Two #b"), null, Status.Done, null);
        w.SetArchived(w.ProjectOf(Add(w, "Three @old #c")), true);
        Equal("a", string.Join(",", w.OpenTags()));
        Equal("a,b,c", string.Join(",", w.AllTags()));
    }

    public static void Moving_a_card_sets_order_column_and_project()
    {
        var w = New();
        Add(w, "One");
        var two = Add(w, "Two");
        var three = Add(w, "Three");
        w.MoveTask(three, null, Status.Todo, two);
        Equal("One,Three,Two", Titles(w, null, Status.Todo));

        var home = w.AddProject("Home");
        w.MoveTask(three, home, Status.Doing, null);
        Equal("One,Two", Titles(w, null, Status.Todo));
        Equal("Three", Titles(w, home, Status.Doing));
    }

    public static void Dropping_a_card_on_itself_keeps_its_place()
    {
        var w = New();
        var one = Add(w, "One");
        Add(w, "Two");
        w.MoveTask(one, null, Status.Todo, one);
        Equal("One,Two", Titles(w, null, Status.Todo));
    }

    public static void Done_shows_last_seven_days_newest_first()
    {
        var w = New();
        var old = Add(w, "Old");
        var recent = Add(w, "Recent");
        var latest = Add(w, "Latest");
        w.MoveTask(old, null, Status.Done, null);
        now = now.AddDays(5);
        w.MoveTask(recent, null, Status.Done, null);
        now = now.AddDays(3);
        w.MoveTask(latest, null, Status.Done, null);
        Equal("Latest,Recent", Titles(w, null, Status.Done));
        Equal("Old", w.Search("old").Single().Title);

        w.MoveTask(latest, null, Status.Todo, null);
        Equal(null, latest.CompletedAt);
    }

    public static void Reordering_done_keeps_completion_time()
    {
        var w = New();
        var task = Add(w, "Task");
        w.MoveTask(task, null, Status.Done, null);
        var completed = task.CompletedAt;
        now = now.AddDays(1);
        w.MoveTask(task, null, Status.Done, null);
        Equal(completed, task.CompletedAt);
    }

    public static void Delete_can_be_undone_in_place()
    {
        var w = New();
        Add(w, "One");
        var two = Add(w, "Two");
        Add(w, "Three");
        var index = w.DeleteTask(two);
        Equal("One,Three", Titles(w, null, Status.Todo));
        w.RestoreTask(two, index);
        Equal("One,Two,Three", Titles(w, null, Status.Todo));
    }

    public static void Search_needs_every_word_and_looks_everywhere()
    {
        var w = New();
        var task = Add(w, "Fix login @locus #urgent");
        w.EditTask(task, new TaskDetails { Title = task.Title, Notes = "Safari only", Project = w.ProjectOf(task), Tags = task.Tags });
        Add(w, "Fix door @home");
        Equal(2, w.Search("fix").Count);
        Equal(task, w.Search("FIX locus urgent safari").Single());
        Equal(0, w.Search("login home").Count);
        Equal(0, w.Search(" ").Count);
    }

    public static void Changes_are_announced()
    {
        var w = New();
        var count = 0;
        w.Changed += (s, e) => count++;
        var task = Add(w, "One @home");
        w.MoveTask(task, null, Status.Done, null);
        w.DeleteTask(task);
        Equal(3, count);
    }

    // ---- Backlog, priority, steps and images ----

    public static void Parse_reads_priority_only_as_its_own_word()
    {
        Equal(Priority.High, CaptureParser.Parse("Pay rent ! @home").Priority);
        Equal(Priority.Urgent, CaptureParser.Parse("!! Pay rent").Priority);
        Equal("Pay rent", CaptureParser.Parse("!! Pay rent").Title);
        var plain = CaptureParser.Parse("Ship it! Now!! a != b !!!");
        Equal(Priority.None, plain.Priority);
        Equal("Ship it! Now!! a != b !!!", plain.Title);
    }

    public static void Backlog_is_a_column_of_its_own()
    {
        var w = New();
        var idea = w.Add(w.Parse("Vague idea"), null, Status.Backlog);
        Add(w, "Clear task");
        Equal("Vague idea", Titles(w, null, Status.Backlog));
        Equal("Clear task", Titles(w, null, Status.Todo));
        w.MoveTask(idea, null, Status.Todo, null);
        Equal("Clear task,Vague idea", Titles(w, null, Status.Todo));
    }

    public static void Edit_cleans_steps()
    {
        var w = New();
        var task = Add(w, "Task");
        w.EditTask(task, new TaskDetails
        {
            Title = "Task", Priority = Priority.High, Images = new string[0],
            Steps = new[] { new Step { Text = " One ", IsDone = true }, new Step { Text = " " }, new Step { Text = "Two" } }
        });
        Equal("One True,Two False", string.Join(",", task.Steps.Select(s => s.Text + " " + s.IsDone)));
        Equal(null, task.Images);
        Equal(task, w.Search("two").Single());
        w.EditTask(task, new TaskDetails { Title = "Task" });
        Equal(null, task.Steps);
        Equal(Priority.None, task.Priority);
    }

    public static void New_fields_are_saved()
    {
        InFolder((store, folder) =>
        {
            var w = New();
            var task = w.Add(w.Parse("Idea !! @home"), null, Status.Backlog, new[] { "a.png" });
            w.AddImages(task, new[] { "b.png" });
            w.EditTask(task, new TaskDetails
            {
                Title = task.Title, Project = w.ProjectOf(task), Tags = task.Tags, Priority = task.Priority, Images = task.Images,
                Steps = new[] { new Step { Text = "One", IsDone = true } }
            });
            var home = w.FindProject("home");
            w.SetPinned(home, true);
            w.SetProjectDetails(home, "Notes", new[] { "https://example.com" });
            store.Save(w.Document);

            var document = store.Load().Document;
            var loaded = document.Tasks.Single();
            Equal("Backlog Urgent a.png b.png One True", string.Join(" ", loaded.Status, loaded.Priority,
                string.Join(" ", loaded.Images), loaded.Steps.Single().Text, loaded.Steps.Single().IsDone));
            Equal("True Notes https://example.com", string.Join(" ", document.Projects[0].Pinned, document.Projects[0].Notes, document.Projects[0].Links.Single()));
        });
    }

    public static void Version_1_file_opens_and_is_saved_as_version_2()
    {
        InFolder((store, folder) =>
        {
            var file = Path.Combine(folder, "locus.json");
            File.WriteAllText(file, "{\"version\":1,\"tasks\":[{\"title\":\"Old\"}]}");
            var document = store.Load().Document;
            Equal(Status.Todo, document.Tasks.Single().Status);
            store.Save(document);
            Equal(true, File.ReadAllText(file).Contains("\"version\": 2"));
        });
    }

    public static void Only_images_that_no_file_names_are_deleted()
    {
        InFolder((store, folder) =>
        {
            var images = Directory.CreateDirectory(Store.ImageFolder(folder)).FullName;
            Func<string> image = () => { var name = Guid.NewGuid().ToString("N") + ".png"; File.WriteAllText(Path.Combine(images, name), ""); return name; };
            var used = image();
            var inBackup = image();
            var unused = image();
            File.SetAttributes(Path.Combine(images, unused), FileAttributes.ReadOnly);
            File.WriteAllText(Path.Combine(images, "mine.png"), "");

            store.DeleteUnusedImages(); // Without a data file, nothing is known about the images.
            Equal(4, Directory.GetFiles(images).Length);

            var w = New();
            var task = w.Add(w.Parse("Task"), null, Status.Todo, new[] { used, inBackup });
            store.Save(w.Document);
            w.EditTask(task, new TaskDetails { Title = "Task", Images = new[] { used } });
            store.Save(w.Document);
            store.DeleteUnusedImages();
            Equal(false, File.Exists(Path.Combine(images, unused)));
            Equal(3, Directory.GetFiles(images).Length);
        });
    }

    public static void Images_outside_the_folder_are_ignored()
    {
        InFolder((store, folder) =>
        {
            File.WriteAllText(Path.Combine(folder, "locus.json"),
                "{\"version\":2,\"tasks\":[{\"title\":\"A\",\"images\":[\"..\\\\x.png\",\"..\",\"run.exe\",\"x.png.\",\"ok.png\",null]}]}");
            Equal("ok.png", store.Load().Document.Tasks.Single().Images.Single());
        });
    }

    // ---- Pins, notes and links ----

    static string Order(Workspace w) { return string.Join("", w.ActiveProjects.Select(p => p.Name + (p.Pinned ? "*" : ""))); }

    public static void Pinned_projects_come_first_and_moving_changes_the_pin()
    {
        var w = New();
        var a = w.AddProject("A");
        var b = w.AddProject("B");
        var c = w.AddProject("C");
        var d = w.AddProject("D");
        w.SetPinned(d, true);
        w.SetPinned(b, true);
        Equal("B*D*AC", Order(w));
        w.MoveProject(b, a); // On the border: still pinned, now the last one.
        Equal("D*B*AC", Order(w));
        w.MoveProject(c, d); // Among the pinned ones.
        Equal("C*D*B*A", Order(w));
        w.MoveProject(d, null); // Below the others.
        Equal("C*B*AD", Order(w));
        w.MoveProject(d, a);
        Equal("C*B*DA", Order(w));
        w.MoveProject(d, d);
        Equal("C*B*DA", Order(w));
    }

    public static void Links_are_web_addresses_or_paths()
    {
        Equal("https://github.com/me/app", Workspace.CleanLink(" github.com/me/app "));
        Equal("http://localhost:3000", Workspace.CleanLink("http://localhost:3000"));
        Equal("https://localhost:3000/x", Workspace.CleanLink("localhost:3000/x"));
        Equal(@"C:\My files\app", Workspace.CleanLink("\"C:\\My files\\app\""));
        Equal(@"\\server\share", Workspace.CleanLink(@"\\server\share"));
        foreach (var bad in new[] { null, " ", "hello", "two words.com", "javascript:alert(1)", "ftp://a.com", "https://", @"..\x", "file:///c:/x" })
            Equal(null, Workspace.CleanLink(bad));
    }

    public static void Any_change_to_a_task_counts_as_using_the_project()
    {
        var w = New();
        var task = Add(w, "Task @home");
        var home = w.ProjectOf(task);
        now = now.AddDays(1);
        w.MoveTask(task, home, Status.Doing, null);
        Equal(now, home.LastUsedAt);
        now = now.AddDays(1);
        w.SetPriority(task, Priority.High);
        Equal(now, home.LastUsedAt);
    }

    // ---- Storage ----

    public static void Save_and_load_keep_everything()
    {
        InFolder((store, folder) =>
        {
            var w = New();
            var task = Add(w, "Caf\u00e9 \"quoted\" \u2713 @home #a #b");
            w.EditTask(task, new TaskDetails { Title = task.Title, Notes = "Line 1\nLine 2", Project = w.ProjectOf(task), Tags = task.Tags });
            w.MoveTask(task, w.FindProject("home"), Status.Done, null);
            w.SetCollapsed(w.FindProject("home"), true);
            store.Save(w.Document);

            var result = store.Load();
            var loaded = result.Document.Tasks.Single();
            Equal(null, result.DamagedFile);
            Equal(false, result.FromBackup);
            Equal(task.Title, loaded.Title);
            Equal(task.Notes, loaded.Notes);
            Equal("a b", string.Join(" ", loaded.Tags));
            Equal(Status.Done, loaded.Status);
            Equal(task.CompletedAt, loaded.CompletedAt);
            Equal(DateTimeKind.Utc, loaded.CompletedAt.Value.Kind);
            Equal(result.Document.Projects.Single().Id, loaded.ProjectId);
            Equal(true, result.Document.Projects.Single().Collapsed);
        });
    }

    public static void First_run_starts_empty_without_writing()
    {
        InFolder((store, folder) =>
        {
            Equal(0, store.Load().Document.Tasks.Count);
            Equal(0, Directory.GetFiles(folder).Length);
        });
    }

    public static void Damaged_file_is_kept_and_backup_used()
    {
        foreach (var damage in new[] { "", "{ \"version\": 1, \"tas", "\0\0\0\0", "null", "{}" })
            InFolder((store, folder) =>
            {
                var w = New();
                Add(w, "First");
                store.Save(w.Document);
                Add(w, "Second");
                store.Save(w.Document);
                File.WriteAllText(Path.Combine(folder, "locus.json"), damage);

                var result = store.Load();
                Equal(true, result.FromBackup);
                Equal("First", result.Document.Tasks.Single().Title);
                Equal(damage, File.ReadAllText(result.DamagedFile));

                store.Save(result.Document);
                Equal("First", store.Load().Document.Tasks.Single().Title);
            });
    }

    public static void Settings_are_kept_and_damage_means_defaults()
    {
        InFolder((store, folder) =>
        {
            Equal(null, Settings.Load(folder).Theme);
            new Settings { Theme = "dark", Shortcut = "Ctrl+Alt+T" }.Save(folder);
            new Settings { Theme = "light", Shortcut = "Ctrl+Alt+T", Color = "#D6547E", Background = "picture", PictureVisibility = 70 }.Save(folder);
            var saved = Settings.Load(folder);
            Equal("light Ctrl+Alt+T #D6547E picture 70", string.Join(" ", saved.Theme, saved.Shortcut, saved.Color, saved.Background, saved.PictureVisibility));
            File.WriteAllText(Path.Combine(folder, "settings.json"), "{ oops");
            Equal(null, Settings.Load(folder).Shortcut);
        });
    }

    public static void Newer_file_is_refused_and_untouched()
    {
        InFolder((store, folder) =>
        {
            var file = Path.Combine(folder, "locus.json");
            File.WriteAllText(file, "{\"version\":99}");
            Throws<NotSupportedException>(() => store.Load());
            Equal("{\"version\":99}", File.ReadAllText(file));
        });
    }

    public static void File_saved_by_another_editor_opens()
    {
        InFolder((store, folder) =>
        {
            File.WriteAllText(Path.Combine(folder, "locus.json"),
                "{\"version\":1,\"tasks\":[{\"title\":\"Caf\u00e9\",\"status\":\"todo\"}]}", System.Text.Encoding.UTF8);
            var result = store.Load();
            Equal(null, result.DamagedFile);
            Equal("Caf\u00e9", result.Document.Tasks.Single().Title);
        });
    }

    public static void Hand_edited_gaps_are_repaired()
    {
        InFolder((store, folder) =>
        {
            File.WriteAllText(Path.Combine(folder, "locus.json"),
                "{\"version\":1,\"tasks\":[{\"title\":\"Loose\",\"projectId\":\"gone\",\"status\":\"doing\"}]}");
            var w = new Workspace(store.Load().Document);
            Equal("Loose", Titles(w, null, Status.Doing));
            Equal(1, w.Search("loose").Count);
        });
    }

    public static void Unsafe_values_in_the_file_are_replaced()
    {
        InFolder((store, folder) =>
        {
            File.WriteAllText(Path.Combine(folder, "locus.json"),
                "{\"version\":2,\"projects\":[{\"name\":\"A\",\"color\":\"ContextColor http://localhost/x.icc 1.0,0,0,0\","
                + "\"links\":[\"ms-settings:\",null,\"example.com\",\"https://example.com\",\"C:\\\\x\"]},{\"name\":\"B\",\"color\":\"#a1B2c3\"}],"
                + "\"tasks\":[{\"title\":\"T\",\"tags\":[null,\" \",\"Web\",\"web\"]}]}");
            var document = store.Load().Document;
            Equal(true, Workspace.IsColor(document.Projects[0].Color));
            Equal("#a1B2c3", document.Projects[1].Color);
            Equal(@"https://example.com C:\x", string.Join(" ", document.Projects[0].Links));
            Equal("web", string.Join(" ", document.Tasks.Single().Tags));
        });
    }

    public static void Only_hex_codes_are_colors()
    {
        foreach (var good in new[] { "#5E6AD2", "#abc" }) Equal(true, Workspace.IsColor(good));
        foreach (var bad in new[] { null, "", "red", "#12", "#5E6AD2\n", "#GGGGGG", "sc#1,0,0,0", "ContextColor file:///c:/x.icc 1,0" })
            Equal(false, Workspace.IsColor(bad));
    }

    // ---- Setup ----

    public static void Setup_installs_updates_and_uninstalls()
    {
        const string entry = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Locus";
        var testKey = @"Software\LocusTest-" + Guid.NewGuid().ToString("N");
        InFolder((store, folder) =>
        {
            var root = Registry.CurrentUser.CreateSubKey(testKey);
            try
            {
                var target = Path.Combine(folder, "Program Files", "Locus");
                var installer = new Installer(target, folder, root);
                var self = Assembly.GetExecutingAssembly().Location;
                Equal(false, installer.IsInstalled);
                for (var i = 0; i < 2; i++) // The second time is an update.
                    using (var app = File.OpenRead(self)) installer.Install(app, self);

                Equal(true, installer.IsInstalled);
                Equal(new FileInfo(self).Length, new FileInfo(installer.AppPath).Length);
                Equal(true, File.Exists(Path.Combine(folder, "Locus.lnk")));
                using (var key = root.OpenSubKey(entry))
                    Equal("\"" + installer.UninstallerPath + "\"", key.GetValue("UninstallString"));

                installer.Uninstall();
                Equal(false, installer.IsInstalled);
                Equal(false, File.Exists(Path.Combine(folder, "Locus.lnk")));
                Equal(null, root.OpenSubKey(entry));
            }
            finally
            {
                root.Dispose();
                Registry.CurrentUser.DeleteSubKeyTree(testKey, false);
            }
        });
    }

    // ---- Helpers ----

    static Workspace New() { return new Workspace(new Document(), () => now); }

    static TaskItem Add(Workspace w, string text) { return w.Add(CaptureParser.Parse(text)); }

    static string Titles(Workspace w, Project project, Status status)
    {
        return string.Join(",", w.Column(project, status).Select(t => t.Title));
    }

    static void InFolder(Action<Store, string> test)
    {
        var folder = Path.Combine(Path.GetTempPath(), "locus-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try { test(new Store(folder), folder); }
        finally { Directory.Delete(folder, true); }
    }

    static void Equal(object expected, object actual)
    {
        if (!Equals(expected, actual))
            throw new Exception(string.Format("expected <{0}> but got <{1}>", expected ?? "null", actual ?? "null"));
    }

    static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception("expected " + typeof(T).Name);
    }
}
