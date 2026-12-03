using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dota2Hotkeys
{
    public sealed class Account : INotifyPropertyChanged
    {
        string personaName;
        internal string LocalId { get; set; }
        public string Name
        {
            get { return String.IsNullOrWhiteSpace(personaName) ? Language.Get("UnknownAccount", LocalId) : personaName; }
            set { personaName = value; }
        }
        public event PropertyChangedEventHandler PropertyChanged;
        internal void RefreshLanguage()
        {
            if (PropertyChanged != null && String.IsNullOrWhiteSpace(personaName))
                PropertyChanged(this, new PropertyChangedEventArgs(String.Empty));
        }
        public string SteamId { get; set; }
        public string GameFolder { get; set; }
        public ImageSource Avatar { get; set; }
        public string Initial { get { return StringInfo.GetNextTextElement(Name).ToUpperInvariant(); } }
        public string Caption { get { return "SteamID  " + SteamId; } }
        public override string ToString() { return Name + " · " + SteamId; }
    }

    public static partial class Steam
    {
        const ulong SteamBase = 76561197960265728UL;
        public static readonly string AppFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dota2Hotkeys");
        static readonly string Preference = Path.Combine(AppFolder, "steam.txt");

        public static string Normalize(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) return null;
            try
            {
                path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
                if (!Path.IsPathRooted(path)) return null;
                var dir = new DirectoryInfo(path);
                if (dir.Name.Equals("steam.exe", StringComparison.OrdinalIgnoreCase) ||
                    dir.Name.Equals("userdata", StringComparison.OrdinalIgnoreCase)) dir = dir.Parent;
                return dir != null && Directory.Exists(Path.Combine(dir.FullName, "userdata")) ? dir.FullName : null;
            }
            catch (Exception e) { if (!IsPathError(e)) throw; return null; }
        }

        public static void Remember(string path)
        {
            Directory.CreateDirectory(AppFolder);
            File.WriteAllText(Preference, path);
        }

        static Dictionary<string, string> ReadNames(string root)
        {
            var names = new Dictionary<string, string>();
            string path = Path.Combine(root, "config", "loginusers.vdf");
            if (!File.Exists(path)) return names;
            string vdf = File.ReadAllText(path);
            // Entries are flat, but a quoted nickname may contain braces or escaped quotes.
            const string quoted = @"""(?:\\.|[^""\\])*""";
            var entries = Regex.Matches(vdf, @"""(?<id>\d{17})""\s*\{(?<body>(?:" + quoted + @"|[^""{}])*)\}");
            foreach (Match entry in entries)
            {
                var name = Regex.Match(entry.Groups["body"].Value, @"""PersonaName""\s*""(?<name>(?:\\.|[^""\\])*)""", RegexOptions.IgnoreCase);
                if (name.Success)
                    names[entry.Groups["id"].Value] = Regex.Replace(name.Groups["name"].Value, @"\\([""\\])", "$1").Trim();
            }
            return names;
        }

        public static List<Account> Accounts(string root)
        {
            if (root == null) return new List<Account>();
            var names = ReadNames(root);
            var accounts = new List<Account>();
            foreach (var folder in new DirectoryInfo(Path.Combine(root, "userdata")).GetDirectories())
            {
                uint number;
                if (!UInt32.TryParse(folder.Name, NumberStyles.None, CultureInfo.InvariantCulture, out number) || number == 0) continue;
                string game = Path.Combine(folder.FullName, "570");
                if (!Directory.Exists(game)) continue;
                string id = (SteamBase + number).ToString(CultureInfo.InvariantCulture);
                string name;
                names.TryGetValue(id, out name);
                var account = new Account { Name = name, LocalId = folder.Name, SteamId = id, GameFolder = game };
                foreach (var extension in new[] { ".png", ".jpg", ".jpeg" })
                {
                    string avatar = Path.Combine(root, "config", "avatarcache", id + extension);
                    if (!File.Exists(avatar)) continue;
                    try
                    {
                        using (var file = File.OpenRead(avatar))
                        {
                            var bitmap = new BitmapImage();
                            bitmap.BeginInit();
                            bitmap.CacheOption = BitmapCacheOption.OnLoad;
                            bitmap.DecodePixelWidth = 96;
                            bitmap.StreamSource = file;
                            bitmap.EndInit();
                            bitmap.Freeze();
                            account.Avatar = bitmap;
                        }
                        break;
                    }
                    catch (Exception e)
                    {
                        if (!(e is IOException || e is NotSupportedException || e is FormatException ||
                              e is UnauthorizedAccessException || e is System.Runtime.InteropServices.COMException)) throw;
                    }
                }
                accounts.Add(account);
            }
            return accounts.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.SteamId).ToList();
        }
    }
}
