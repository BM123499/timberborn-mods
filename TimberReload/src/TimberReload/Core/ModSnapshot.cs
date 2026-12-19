using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace TimberReload.Core
{
    /// <summary>A file changed, or was locked, after the poll that found it.</summary>
    public sealed class BuildInProgressException : Exception
    {
        public BuildInProgressException(string file) : base(file + " is being rebuilt.")
        {
        }
    }

    /// <summary>What a mod folder holds: every file but the symbols, by content.</summary>
    public static class ModSnapshot
    {
        // Shared by the watcher's thread and the main thread (a build is checked again just before it is applied).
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

        /// <summary>The bytes of a file, only if they are the ones <paramref name="snapshot"/> saw.</summary>
        public static byte[] ReadChecked(string modDir, string path, IReadOnlyDictionary<string, string> snapshot)
        {
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(Path.Combine(modDir, path));
            }
            catch (IOException)
            {
                throw new BuildInProgressException(path);
            }
            catch (UnauthorizedAccessException)
            {
                throw new BuildInProgressException(path);
            }

            using (var sha = SHA256.Create())
            {
                if (!snapshot.TryGetValue(path, out var seen) || seen != Convert.ToBase64String(sha.ComputeHash(bytes)))
                {
                    throw new BuildInProgressException(path);
                }
            }

            return bytes;
        }

        // Read again only when size or time changed: this runs every second.
        private static string Hash(FileInfo file)
        {
            // Opened even when unchanged, so a file that is being written shows.
            using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                (long size, DateTime written, string hash) known;
                bool cached;
                lock (Hashes)
                {
                    cached = Hashes.TryGetValue(file.FullName, out known);
                }

                if (cached && known.size == file.Length && known.written == file.LastWriteTimeUtc)
                {
                    return known.hash;
                }

                using (var sha = SHA256.Create())
                {
                    var hash = Convert.ToBase64String(sha.ComputeHash(stream));
                    lock (Hashes)
                    {
                        Hashes[file.FullName] = (file.Length, file.LastWriteTimeUtc, hash);
                    }

                    return hash;
                }
            }
        }
    }
}
