using System.Collections.Generic;
using System.Linq;

namespace Locus.Core
{
    /// <summary>A project or tag, as shown in the capture window.</summary>
    public sealed class Suggestion
    {
        public string Symbol { get; set; }
        public string Name { get; set; }
        public string Color { get; set; }

        /// <summary>For example "New project". Null for things that already exist.</summary>
        public string Detail { get; set; }

        /// <summary>What goes into the text, without the symbol.</summary>
        public string Insert { get; set; }

        /// <summary>The text already names this item in full, so choosing it changes nothing.</summary>
        public bool AlreadyTyped { get; set; }

        public static Suggestion ForProject(Workspace workspace, string typed)
        {
            var project = workspace.FindProject(typed);
            return new Suggestion
            {
                Symbol = "@",
                Name = project == null ? typed : project.Name,
                Color = project == null ? workspace.NextColor : project.Color,
                Detail = project == null ? "New project" : null,
                Insert = typed,
                AlreadyTyped = true
            };
        }

        public static Suggestion ForTag(string tag)
        {
            return new Suggestion { Symbol = "#", Name = tag, Color = Workspace.TagColor(tag), Insert = tag };
        }

        public static Suggestion ForPriority(Priority priority)
        {
            var isUrgent = priority == Priority.Urgent;
            return new Suggestion { Symbol = isUrgent ? "!!" : "!", Name = isUrgent ? "Urgent" : "High priority", Color = isUrgent ? "#EB5757" : "#F2A33B" };
        }
    }

    /// <summary>Suggestions for the "@project" or "#tag" that the cursor is in.</summary>
    public sealed class Completion
    {
        private const int MaxMatches = 5;

        private string text;
        private int start;
        private int end;

        public List<Suggestion> Items { get; private set; }

        /// <summary>Returns null when there is nothing to suggest.</summary>
        public static Completion At(Workspace workspace, string text, int caret)
        {
            var start = caret;
            while (start > 0 && !char.IsWhiteSpace(text[start - 1])) start--;
            var end = caret;
            while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;

            var word = text.Substring(start, end - start).TrimEnd('.', ',', ';', ':', '!', '?');
            end = start + word.Length;
            if (caret <= start || caret > end || (word[0] != '#' && word[0] != '@')) return null;

            var typed = word.Substring(1);
            if (!typed.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_')) return null;

            // Only the first "@project" counts, so don't offer to complete a second one.
            if (word[0] == '@' && workspace.Parse(text.Substring(0, start)).Project != null) return null;

            var items = word[0] == '@' ? Projects(workspace, word, typed) : Tags(workspace, word, typed);
            return items.Count == 0 ? null : new Completion { text = text, start = start, end = end, Items = items };
        }

        /// <summary>Returns the text with the suggestion filled in, and where the cursor goes.</summary>
        public string Apply(Suggestion item, out int caret)
        {
            var before = text.Substring(0, start) + item.Symbol + item.Insert + " ";
            caret = before.Length;
            return before + text.Substring(end).TrimStart(' ');
        }

        private static List<Suggestion> Projects(Workspace workspace, string word, string typed)
        {
            var exact = workspace.FindProject(typed);
            var items = workspace.SuggestProjects(typed)
                .Select(p => new Suggestion
                {
                    Symbol = "@",
                    Name = p.Name,
                    Color = p.Color,
                    Insert = CaptureParser.Slug(p.Name),
                    AlreadyTyped = p == exact
                })
                .Where(s => s.Insert != "")
                .Take(MaxMatches)
                .ToList();
            if (exact == null && CaptureParser.Parse(word).Project != null)
                items.Add(Suggestion.ForProject(workspace, typed));
            return items;
        }

        private static List<Suggestion> Tags(Workspace workspace, string word, string typed)
        {
            typed = typed.ToLowerInvariant();
            var tags = workspace.AllTags();
            var items = tags.Where(t => t.Contains(typed))
                .OrderByDescending(t => t == typed)
                .ThenByDescending(t => t.StartsWith(typed, System.StringComparison.Ordinal))
                .Take(MaxMatches)
                .Select(Suggestion.ForTag)
                .ToList();
            foreach (var item in items) item.AlreadyTyped = item.Name == typed;

            if (!tags.Contains(typed) && CaptureParser.Parse(word).Tags.Count > 0)
            {
                var added = Suggestion.ForTag(typed);
                added.Detail = "New tag";
                added.AlreadyTyped = true;
                items.Add(added);
            }
            return items;
        }
    }
}
