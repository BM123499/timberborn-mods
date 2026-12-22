using System;
using System.Collections.Generic;

namespace TimberReload.Core
{
    public enum ReasonKind { Added, Changed, Removed, Note }

    /// <summary>One line of a mod's reasons as the panel draws it: a file and what happened to it, or a plain note.</summary>
    public readonly struct ReasonLine
    {
        private const string Startup = " changed, and the game reads it only at startup";

        private ReasonLine(ReasonKind kind, string text)
        {
            Kind = kind;
            Text = text;
        }

        public ReasonKind Kind { get; }
        public string Text { get; }

        public static ReasonLine Parse(string reason)
        {
            if (Strip(reason, Startup, out var file))
            {
                return new ReasonLine(ReasonKind.Changed, file + ", read only at startup");
            }

            if (Strip(reason, " added", out file))
            {
                return new ReasonLine(ReasonKind.Added, file);
            }

            if (Strip(reason, " removed", out file))
            {
                return new ReasonLine(ReasonKind.Removed, file);
            }

            if (Strip(reason, " changed", out file) || Strip(reason, " rebuilt", out file))
            {
                return new ReasonLine(ReasonKind.Changed, file);
            }

            return new ReasonLine(ReasonKind.Note, reason);
        }

        public static (int added, int changed, int removed) Count(IEnumerable<string> reasons)
        {
            int added = 0, changed = 0, removed = 0;
            foreach (var reason in reasons)
            {
                switch (Parse(reason).Kind)
                {
                    case ReasonKind.Added: added++; break;
                    case ReasonKind.Changed: changed++; break;
                    case ReasonKind.Removed: removed++; break;
                }
            }

            return (added, changed, removed);
        }

        // A file's reason ends in the word for what happened; the notes are sentences or "and N more", which don't.
        // The name itself may have spaces.
        private static bool Strip(string reason, string ending, out string file)
        {
            file = null;
            if (!reason.EndsWith(ending, StringComparison.Ordinal))
            {
                return false;
            }

            file = reason.Substring(0, reason.Length - ending.Length);
            return file.Length > 0;
        }
    }
}
