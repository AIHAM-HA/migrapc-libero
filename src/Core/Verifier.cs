using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace MigraPC.Core
{
    public sealed class VerifyResult
    {
        public long Checked;
        public long Different;
        public long Unreadable;
        public bool Cancelled;
        public readonly List<string> Problems = new List<string>();
    }

    /// <summary>Confronto SHA-256 tra origine e copia (a campione o completo).</summary>
    public static class Verifier
    {
        /// <summary>Scelta deterministica del campione: circa un file ogni "modulus".</summary>
        public static bool IsSelected(string relativePath, VerifyMode mode, long modulus)
        {
            if (mode == VerifyMode.None) return false;
            if (mode == VerifyMode.Full || modulus <= 1) return true;
            uint h = 2166136261;                        // FNV-1a 32 bit
            foreach (char c in relativePath.ToLowerInvariant()) { h ^= c; h *= 16777619; }
            return (h % (uint)Math.Min(modulus, uint.MaxValue)) == 0;
        }

        public static string Sha256(string path, CancelFlag cancel)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] buf = new byte[1 << 20];
                int n;
                while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                {
                    if (cancel != null && cancel.IsCancelled) return null;
                    sha.TransformBlock(buf, 0, n, null, 0);
                }
                sha.TransformFinalBlock(buf, 0, 0);
                return BitConverter.ToString(sha.Hash).Replace("-", "");
            }
        }

        /// <summary>Confronta i file presenti nella copia con quelli di origine.</summary>
        public static void VerifyTree(string srcRoot, string dstRoot, bool recursive, VerifyMode mode, long totalFilesHint,
                                      VerifyResult acc, Action<string> onFile, CancelFlag cancel)
        {
            if (mode == VerifyMode.None || !Directory.Exists(dstRoot)) return;
            long modulus = mode == VerifyMode.Sample ? Math.Max(1, totalFilesHint / 100) : 1;
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(dstRoot, "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
                foreach (string dst in files)
                {
                    if (cancel != null && cancel.IsCancelled) { acc.Cancelled = true; return; }
                    string rel = dst.Substring(Util.TrimSlash(dstRoot).Length).TrimStart('\\');
                    if (!IsSelected(rel, mode, modulus)) continue;
                    string src = Path.Combine(srcRoot, rel);
                    if (onFile != null) onFile(rel);
                    if (!File.Exists(src))
                    {
                        acc.Unreadable++;
                        Util.Add(acc.Problems, "Origine non piu' presente (non verificabile): " + src, 100);
                        continue;
                    }
                    try
                    {
                        string a = Sha256(src, cancel);
                        string b = Sha256(dst, cancel);
                        if (a == null || b == null) { acc.Cancelled = true; return; }
                        acc.Checked++;
                        if (!string.Equals(a, b, StringComparison.Ordinal))
                        {
                            acc.Different++;
                            Util.Add(acc.Problems, "DIVERSO: " + src, 100);
                        }
                    }
                    catch (Exception e)
                    {
                        acc.Unreadable++;
                        Util.Add(acc.Problems, "Non leggibile (" + e.Message + "): " + src, 100);
                    }
                }
            }
            catch (Exception e)
            {
                acc.Unreadable++;
                Util.Add(acc.Problems, "Verifica interrotta in " + dstRoot + ": " + e.Message, 100);
            }
        }
    }
}
