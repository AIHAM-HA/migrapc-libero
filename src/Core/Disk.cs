using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MigraPC.Core
{
    public sealed class DiskInfo
    {
        public string Root;
        public string Format;
        public long FreeBytes;
        public long TotalBytes;
        public string Error;
        public bool Ok { get { return Error == null; } }
    }

    public sealed class DiskVerdict
    {
        public bool NeedFft;
        public readonly List<string> Blocks = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public bool Allowed { get { return Blocks.Count == 0; } }
    }

    public static class DiskCheck
    {
        public const long Fat32MaxFile = 4294967295L;   // 4 GiB - 1 byte
        public const long Fat16MaxFile = 2147483647L;   // 2 GiB - 1 byte

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetVolumeInformationW(string root, StringBuilder volName, int volNameSize,
            out uint serial, out uint maxComponent, out uint flags, StringBuilder fsName, int fsNameSize);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetDiskFreeSpaceExW(string dir, out ulong freeAvailable, out ulong total, out ulong totalFree);

        public static DiskInfo Query(string path)
        {
            DiskInfo d = new DiskInfo();
            try
            {
                string full = Path.GetFullPath(path);
                string root = Path.GetPathRoot(full);
                if (!root.EndsWith("\\")) root += "\\";
                d.Root = root;
                StringBuilder fs = new StringBuilder(64);
                uint serial, maxc, flags;
                if (!GetVolumeInformationW(root, null, 0, out serial, out maxc, out flags, fs, fs.Capacity))
                { d.Error = "Impossibile leggere il formato del disco " + root + " (errore " + Marshal.GetLastWin32Error() + ")."; return d; }
                d.Format = fs.ToString();
                ulong free, total, tfree;
                if (!GetDiskFreeSpaceExW(root, out free, out total, out tfree))
                { d.Error = "Impossibile leggere lo spazio libero di " + root + "."; return d; }
                d.FreeBytes = (long)Math.Min(free, (ulong)long.MaxValue);
                d.TotalBytes = (long)Math.Min(total, (ulong)long.MaxValue);
            }
            catch (Exception e) { d.Error = e.Message; }
            return d;
        }

        /// <summary>Decide se si puo' scrivere sul disco: formato (FAT32/FAT: file troppo grandi), spazio libero, tolleranza date.</summary>
        public static DiskVerdict Evaluate(string format, long freeBytes, long neededBytes, long largestFileBytes)
        {
            DiskVerdict v = new DiskVerdict();
            string f = (format ?? "").Trim().ToUpperInvariant();
            bool isFat32 = f == "FAT32";
            bool isFat16 = f == "FAT" || f == "FAT16";
            bool isExFat = f == "EXFAT";
            bool isNtfs = f == "NTFS" || f == "REFS";

            if (isFat32 || isFat16)
            {
                long limit = isFat32 ? Fat32MaxFile : Fat16MaxFile;
                if (largestFileBytes > limit)
                    v.Blocks.Add("Il disco e' formattato " + format + ": non accetta file piu' grandi di " + Util.FormatBytes(limit + 1) +
                                 " e tra i dati c'e' un file da " + Util.FormatBytes(largestFileBytes) + ". Usa un disco NTFS o exFAT.");
            }
            if (isFat32 || isFat16 || isExFat) v.NeedFft = true;
            if (!isNtfs)
                v.Warnings.Add("Disco " + (string.IsNullOrEmpty(format) ? "con formato sconosciuto" : "formattato " + format) +
                               ": per i backup e' meglio NTFS. Le date dei file hanno meno precisione (si usa una tolleranza di 2 secondi).");

            if (neededBytes > freeBytes)
                v.Blocks.Add("Spazio insufficiente: servono " + Util.FormatBytes(neededBytes) + ", liberi " + Util.FormatBytes(freeBytes) + ".");
            else if (freeBytes - neededBytes < Math.Max(neededBytes / 20, 100L * 1024 * 1024))
                v.Warnings.Add("Spazio quasi al limite: servono " + Util.FormatBytes(neededBytes) + ", liberi " + Util.FormatBytes(freeBytes) + ".");
            return v;
        }
    }
}
