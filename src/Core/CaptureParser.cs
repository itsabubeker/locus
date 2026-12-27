using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Locus.Core
{
    public sealed class Capture
    {
        public string Title { get; set; }

        /// <summary>The text after '@', or null.</summary>
        public string Project { get; set; }

        public List<string> Tags { get; set; }

        public Priority Priority { get; set; }
    }

    /// <summary>
    /// Reads "Fix login bug @locus #urgent". A marker counts only at the start of a word, so
    /// "C#" and "me@mail.com" stay in the title. So does any second "@project", and a number such
    /// as "#42" unless a tag (or, after '@', a project) has that name. A "!" or "!!" on its own sets the priority.
    /// </summary>
    public static class CaptureParser
    {
        public static Capture Parse(string text, Func<string, bool> isProject = null, Func<string, bool> isTag = null)
        {
            var result = new Capture { Tags = new List<string>() };
            var title = new List<string>();

            foreach (var word in (text ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                var name = MarkerName(word);
                if (name != null && word[0] == '@' && result.Project == null && IsName(name, isProject))
                    result.Project = name;
                else if (name != null && word[0] == '#' && IsName(name, isTag))
                    AddTag(result.Tags, name);
                else if (word == "!" || word == "!!")
                    result.Priority = word == "!" ? Priority.High : Priority.Urgent;
                else
                    title.Add(word);
            }

            result.Title = string.Join(" ", title);
            return result;
        }

        /// <summary>"Client A" becomes "client-a", which is how a project is typed after '@'.</summary>
        public static string Slug(string name)
        {
            var slug = new StringBuilder();
            foreach (var c in name ?? "")
            {
                if (char.IsLetterOrDigit(c)) slug.Append(char.ToLowerInvariant(c));
                else if (slug.Length > 0 && slug[slug.Length - 1] != '-') slug.Append('-');
            }
            return slug.ToString().TrimEnd('-');
        }

        internal static void AddTag(List<string> tags, string tag)
        {
            tag = tag.ToLowerInvariant();
            if (!tags.Contains(tag)) tags.Add(tag);
        }

        private static bool IsName(string name, Func<string, bool> exists)
        {
            return !name.All(char.IsDigit) || (exists != null && exists(name));
        }

        private static string MarkerName(string word)
        {
            if (word[0] != '#' && word[0] != '@') return null;
            var name = word.Substring(1).TrimEnd('.', ',', ';', ':', '!', '?');
            var valid = name.Any(char.IsLetterOrDigit)
                && name.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_');
            return valid ? name : null;
        }
    }
}
