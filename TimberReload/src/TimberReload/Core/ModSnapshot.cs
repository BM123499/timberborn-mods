using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace TimberReload.Core
{
    /// <summary>What a mod folder holds: every file but the symbols, by content.</summary>
    public static class ModSnapshot
    {
        private static readonly Dictionary<string, (long size, DateTime written, string hash)> Hashes =
            new Dictionary<string, (long, DateTime, string)>();

        /// <summary>Null while a file can't be read: a build is writing it.</summary>
        public static IReadOnlyDictionary<string, string> Take(string modDir)
        {
            try
            {
                var files = new Dictionary<string, string>();
                var root = Path.GetFullPath(modDir).TrimEnd(Path.DirectorySeparatorChar);
                foreach (var file in new DirectoryInfo(root).GetFiles("*", SearchOption.AllDirectories))
                {
                    if (!file.Extension.Equals(".pdb", StringComparison.OrdinalIgnoreCase))
                    {
                        files[file.FullName.Substring(root.Length + 1).Replace('\\', '/')] = Hash(file);
                    }
                }

                return files;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        // Read again only when size or time changed: this runs every second, on the game's main thread.
        private static string Hash(FileInfo file)
        {
            // Opened even when unchanged, so a file that is being written shows.
            using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (Hashes.TryGetValue(file.FullName, out var known) && known.size == file.Length
                    && known.written == file.LastWriteTimeUtc)
                {
                    return known.hash;
                }

                using (var sha = SHA256.Create())
                {
                    var hash = Convert.ToBase64String(sha.ComputeHash(stream));
                    Hashes[file.FullName] = (file.Length, file.LastWriteTimeUtc, hash);
                    return hash;
                }
            }
        }
    }
}
