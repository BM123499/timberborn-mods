using System;
using System.IO;
using System.Text;

namespace TimberReload.Core
{
    /// <summary>
    /// Gives a DLL's bytes an identity of their own: a new revision number, because Mono can return the already loaded
    /// assembly for an identical name and version, and a new module id, because Harmony finds a patch method again by
    /// module id and would run the loaded copy's code.
    /// </summary>
    public static class VersionStamp
    {
        // An Assembly table row starts with the hash algorithm (SHA-1), then 4 x 2 version bytes, then 4 flag bytes,
        // which are zero for an unsigned assembly.
        public static byte[] Stamp(byte[] dll, ushort revision)
        {
            var row = -1;
            for (var i = 0; i + 16 <= dll.Length; i++)
            {
                if (dll[i] != 0x04 || dll[i + 1] != 0x80 || dll[i + 2] != 0 || dll[i + 3] != 0
                    || dll[i + 12] != 0 || dll[i + 13] != 0 || dll[i + 14] != 0 || dll[i + 15] != 0)
                {
                    continue;
                }

                if (row >= 0)
                {
                    throw new InvalidDataException("More than one place looks like the assembly version.");
                }

                row = i;
            }

            if (row < 0)
            {
                throw new InvalidDataException("No assembly version found: not an unsigned .NET assembly?");
            }

            var stamped = (byte[])dll.Clone();
            stamped[row + 10] = (byte)revision;
            stamped[row + 11] = (byte)(revision >> 8);
            Guid.NewGuid().ToByteArray().CopyTo(stamped, ModuleIdOffset(stamped));
            return stamped;
        }

        // ECMA-335 II.24.2: the metadata root ("BSJB", a version string, flags) lists the streams; the compiler writes
        // the module id as the first entry of the #GUID stream.
        private static int ModuleIdOffset(byte[] dll)
        {
            var root = IndexOf(dll, "BSJB", 0);
            if (root >= 0)
            {
                var position = root + 16 + BitConverter.ToInt32(dll, root + 12);
                var streams = BitConverter.ToUInt16(dll, position + 2);
                position += 4;
                for (var i = 0; i < streams; i++)
                {
                    var offset = BitConverter.ToInt32(dll, position);
                    var end = Array.IndexOf(dll, (byte)0, position + 8);
                    var name = Encoding.ASCII.GetString(dll, position + 8, end - position - 8);
                    if (name == "#GUID")
                    {
                        return root + offset;
                    }

                    // The name and its terminator are padded to a multiple of 4.
                    position += 8 + ((name.Length + 4) & ~3);
                }
            }

            throw new InvalidDataException("No module id found: not a .NET assembly?");
        }

        private static int IndexOf(byte[] bytes, string ascii, int from)
        {
            for (var i = from; i + ascii.Length <= bytes.Length; i++)
            {
                var j = 0;
                while (j < ascii.Length && bytes[i + j] == ascii[j])
                {
                    j++;
                }

                if (j == ascii.Length)
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
