using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace Dota2Hotkeys
{
    public sealed class Snapshot
    {
        public string SteamId, Name, Kind;
        public DateTime Utc;
        // A missing file is part of a pre-import snapshot, so undo can remove a newly added bind.
        public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        public int Present { get { return Files.Values.Count(data => data != null); } }
    }

    public sealed class BackupEntry : INotifyPropertyChanged
    {
        public string Path { get; set; }
        public string Kind { get; set; }
        public int FileCount { get; set; }
        public string Title { get { return Utc.ToLocalTime().ToString("G", Language.Culture); } }
        public string Details
        {
            get
            {
                string kind = Kind == "manual" ? "ManualBackup" : (Kind == "restore" ? "BeforeRestore" : "BeforeImport");
                return Language.Get(kind) + "  ·  " + Language.Get(FileCount == 1 ? "FileOne" : "FileMany", FileCount);
            }
        }
        public event PropertyChangedEventHandler PropertyChanged;
        internal void RefreshLanguage()
        {
            if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(String.Empty));
        }
        public DateTime Utc { get; set; }
    }

    public static class Hotkeys
    {
        public const string Personal = "remote/cfg/dotakeys_personal.lst";
        const int MaxFile = 8 * 1024 * 1024, MaxTotal = 32 * 1024 * 1024, MaxFiles = 64;
        static readonly Regex ConsolePath = new Regex(@"\A(?:remote|local)/cfg/user_keys(?:_[0-9]{1,3}_slot[0-9]{1,2})?\.vcfg\z", RegexOptions.CultureInvariant);
        public static readonly string BackupFolder = Path.Combine(Steam.AppFolder, "Backups");

        static void Check(bool condition, string key)
        {
            if (!condition) throw Language.Error(key, msg => new InvalidDataException(msg));
        }

        static bool Allowed(string path) { return path == Personal || ConsolePath.IsMatch(path); }

        static byte[] ReadLimited(string path)
        {
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Check(stream.Length <= MaxFile, "ErrFileLarge");
                using (var reader = new BinaryReader(stream)) return reader.ReadBytes((int)stream.Length);
            }
        }

        public static Snapshot ReadAccount(Account account)
        {
            var result = NewSnapshot(account, "manual");
            foreach (string area in new[] { "remote/cfg", "local/cfg" })
            {
                string dir = Path.Combine(account.GameFolder, area);
                if (!Directory.Exists(dir)) continue;
                foreach (string file in Directory.EnumerateFiles(dir))
                {
                    string key = area + "/" + Path.GetFileName(file).ToLowerInvariant();
                    if (!Allowed(key)) continue;
                    result.Files.Add(key, ReadLimited(file));
                    ValidateSize(result);
                }
            }
            return result;
        }

        static Snapshot NewSnapshot(Account account, string kind)
        {
            return new Snapshot { SteamId = account.SteamId, Name = account.Name, Kind = kind, Utc = DateTime.UtcNow };
        }

        public static Snapshot ImportFile(string file)
        {
            if (Path.GetExtension(file).Equals(".zip", StringComparison.OrdinalIgnoreCase)) return ReadBackup(file);
            Check(Path.GetExtension(file).Equals(".lst", StringComparison.OrdinalIgnoreCase), "ErrExtension");
            byte[] data = ReadLimited(file);
            string contents = Encoding.UTF8.GetString(data).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            Check(Regex.IsMatch(contents, @"\A""?KeyBindings""?\s*\{", RegexOptions.IgnoreCase) && contents.TrimEnd().EndsWith("}"),
                "ErrKeyBindings");
            var result = new Snapshot { Name = Path.GetFileName(file), Utc = File.GetLastWriteTimeUtc(file) };
            result.Files.Add(Personal, data);
            return result;
        }

        static void ValidateSize(Snapshot s)
        {
            Check(s.Files.Count <= MaxFiles && s.Files.Values.Where(b => b != null).Sum(b => (long)b.Length) <= MaxTotal,
                "ErrTotalSize");
        }

        static string Hash(byte[] data)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
        }

        public static string SaveBackup(Snapshot snapshot, string folder)
        {
            ValidateSize(snapshot);
            Check(snapshot.Files.Count > 0, "ErrNoFiles");
            string token = Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(folder);
            string dest = Path.Combine(folder, String.Format("{0:yyyyMMdd-HHmmss}_{1}_{2}.zip", snapshot.Utc.ToLocalTime(), snapshot.SteamId, token.Substring(0, 8)));
            string temp = Path.Combine(folder, token + ".tmp");
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    var manifest = new XElement("Dota2Hotkeys", new XAttribute("version", 1), new XAttribute("steamId", snapshot.SteamId),
                        new XAttribute("name", snapshot.Name), new XAttribute("kind", snapshot.Kind), new XAttribute("utc", XmlConvert.ToString(snapshot.Utc, XmlDateTimeSerializationMode.Utc)));
                    foreach (var item in snapshot.Files)
                    {
                        Check(Allowed(item.Key), "ErrPath");
                        var node = new XElement("file", new XAttribute("path", item.Key));
                        if (item.Value == null) node.Add(new XAttribute("missing", true));
                        else
                        {
                            node.Add(new XAttribute("sha256", Hash(item.Value)));
                            using (var target = zip.CreateEntry(item.Key).Open()) target.Write(item.Value, 0, item.Value.Length);
                        }
                        manifest.Add(node);
                    }
                    using (var output = zip.CreateEntry("manifest.xml").Open()) manifest.Save(output);
                }
                ReadBackup(temp);
                File.Move(temp, dest);
                return dest;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        static byte[] EntryBytes(ZipArchiveEntry entry, int limit)
        {
            Check(entry != null && entry.Length <= limit, "ErrEntrySize");
            using (var stream = entry.Open())
            using (var reader = new BinaryReader(stream))
            {
                byte[] data = reader.ReadBytes((int)entry.Length);
                Check(data.Length == entry.Length && stream.ReadByte() == -1, "ErrCorruptFile");
                return data;
            }
        }

        public static Snapshot ReadBackup(string path)
        {
            Check(new FileInfo(path).Length <= MaxTotal + 1024 * 1024, "ErrZipSize");
            using (var file = File.OpenRead(path))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
            {
                Check(zip.Entries.Count <= MaxFiles + 1 && zip.Entries.Select(e => e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == zip.Entries.Count,
                    "ErrEntries");
                XElement root;
                using (var data = new MemoryStream(EntryBytes(zip.GetEntry("manifest.xml"), 64 * 1024)))
                using (var reader = XmlReader.Create(data, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                    root = XElement.Load(reader);
                Check(root.Name == "Dota2Hotkeys" && (string)root.Attribute("version") == "1", "ErrFormat");
                var result = new Snapshot { SteamId = (string)root.Attribute("steamId"), Name = (string)root.Attribute("name"), Kind = (string)root.Attribute("kind"),
                    Utc = XmlConvert.ToDateTime((string)root.Attribute("utc"), XmlDateTimeSerializationMode.Utc) };
                Check(Regex.IsMatch(result.SteamId ?? "", @"\A[0-9]{17}\z") && !String.IsNullOrWhiteSpace(result.Name), "ErrIdentity");
                foreach (var node in root.Elements("file"))
                {
                    string key = (string)node.Attribute("path");
                    Check(key != null && Allowed(key) && !result.Files.ContainsKey(key), "ErrBackupPath");
                    byte[] bytes = null;
                    if ((string)node.Attribute("missing") != "true")
                    {
                        bytes = EntryBytes(zip.GetEntry(key), MaxFile);
                        Check(String.Equals(Hash(bytes), (string)node.Attribute("sha256"), StringComparison.OrdinalIgnoreCase), "ErrIntegrity");
                    }
                    result.Files.Add(key, bytes);
                    ValidateSize(result);
                }
                Check(result.Files.Count > 0 && zip.Entries.Count == result.Present + 1, "ErrContents");
                return result;
            }
        }

        public static List<BackupEntry> History(string folder, Account account, out int unreadable)
        {
            var result = new List<BackupEntry>();
            unreadable = 0;
            if (account == null || !Directory.Exists(folder)) return result;
            foreach (var path in Directory.GetFiles(folder, "*_" + account.SteamId + "_*.zip"))
            {
                try
                {
                    var s = ReadBackup(path);
                    if (s.SteamId != account.SteamId) continue;
                    result.Add(new BackupEntry { Path = path, Utc = s.Utc, Kind = s.Kind, FileCount = s.Present });
                }
                catch (Exception e)
                {
                    if (!(e is IOException || e is XmlException || e is FormatException || e is ArgumentException || e is InvalidDataException || e is UnauthorizedAccessException)) throw;
                    unreadable++;
                }
            }
            return result.OrderByDescending(b => b.Utc).ToList();
        }

        static bool Same(byte[] a, byte[] b)
        {
            return a == null ? b == null : b != null && a.SequenceEqual(b);
        }

        static byte[] Existing(string file)
        {
            try { return ReadLimited(file); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        static void WriteAtomic(string file, byte[] bytes)
        {
            if (bytes == null) { File.Delete(file); return; }
            string dir = Path.GetDirectoryName(file);
            Directory.CreateDirectory(dir);
            string temp = Path.Combine(dir, ".hotkeys-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var s = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    s.Write(bytes, 0, bytes.Length);
                    s.Flush(true);
                }
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        public static void RequireGameClosed()
        {
            var matches = Process.GetProcessesByName("dota2");
            foreach (var process in matches) process.Dispose();
            if (matches.Length != 0) throw Language.Error("ErrCloseGame", msg => new InvalidOperationException(msg));
        }

        // A null result means that all selected files already matched the destination.
        public static string Apply(Account target, IDictionary<string, byte[]> files, string backupRoot, bool restore, Action checkGame)
        {
            using (var mutex = new Mutex(false, @"Local\Dota2Hotkeys-Write-v1"))
            {
                try { if (!mutex.WaitOne(0)) throw Language.Error("ErrBusy", msg => new IOException(msg)); }
                catch (AbandonedMutexException) { /* The previous writer left a verified backup. */ }
                try
                {
                    checkGame();
                    Check(Directory.Exists(target.GameFolder), "ErrTarget");
                    var original = NewSnapshot(target, restore ? "restore" : "import");
                    foreach (var change in files)
                    {
                        Check(Allowed(change.Key), "ErrOutside");
                        var current = Existing(Path.Combine(target.GameFolder, change.Key));
                        if (!Same(current, change.Value)) original.Files.Add(change.Key, current);
                    }
                    if (original.Files.Count == 0) return null;
                    string backup = SaveBackup(original, backupRoot);
                    var applied = new List<string>();
                    try
                    {
                        checkGame();
                        foreach (string key in original.Files.Keys)
                        {
                            string file = Path.Combine(target.GameFolder, key);
                            Check(Same(original.Files[key], Existing(file)), "ErrConcurrent");
                            WriteAtomic(file, files[key]);
                            applied.Add(key);
                            Check(Same(files[key], Existing(file)), "ErrVerify");
                        }
                    }
                    catch (Exception failure)
                    {
                        var failed = new List<string>();
                        applied.Reverse();
                        foreach (string key in applied)
                        {
                            try
                            {
                                string file = Path.Combine(target.GameFolder, key);
                                if (!Same(Existing(file), files[key])) failed.Add(key);
                                else WriteAtomic(file, original.Files[key]);
                            }
                            catch (Exception) { failed.Add(key); }
                        }
                        if (failed.Count != 0) throw Language.Error("ErrRecovery", msg => new IOException(msg, failure), String.Join(", ", failed), backup);
                        throw;
                    }
                    return backup;
                }
                finally { mutex.ReleaseMutex(); }
            }
        }
    }
}
