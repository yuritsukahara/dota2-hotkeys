using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("Dota 2 Hotkeys")]
[assembly: AssemblyProduct("Dota 2 Hotkeys")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace Dota2Hotkeys
{
    public sealed class MainWindow
    {
        public readonly Window Window;
        readonly ComboBox source, target, backupAccount;
        readonly CheckBox gameKeys, consoleKeys;
        readonly ListBox history;
        List<Account> accounts = new List<Account>();
        string steamRoot, externalPath;
        Snapshot visibleSource;
        bool changing;
        readonly string languageFile;
        string steamStatusKey, noticeKey;
        object[] noticeArgs;
        bool noticeError;
        CancellationTokenSource search;

        T Get<T>(string name) where T : FrameworkElement { return (T)Window.FindName(name); }
        Account Source { get { return source.SelectedItem as Account; } }
        Account Target { get { return target.SelectedItem as Account; } }
        Account BackupAccount { get { return backupAccount.SelectedItem as Account; } }
        bool BackupPage { get { return Get<RadioButton>("BackupTab").IsChecked == true; } }

        public MainWindow() : this(null)
        {
            Window.ContentRendered += FindSteam;
            Window.Closed += delegate { if (search != null) search.Cancel(); };
        }

        public MainWindow(string root) : this(root, Path.Combine(Steam.AppFolder, "language.txt")) { }

        public MainWindow(string root, string languageFile)
        {
            this.languageFile = languageFile;
            using (var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Load(stream);
            using (var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("app.ico"))
                Window.Icon = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            using (var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("tangoleague-logo.png"))
                Get<Image>("BrandLogo").Source = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            source = Get<ComboBox>("Source");
            target = Get<ComboBox>("Target");
            backupAccount = Get<ComboBox>("BackupAccount");
            gameKeys = Get<CheckBox>("GameKeys");
            consoleKeys = Get<CheckBox>("ConsoleKeys");
            history = Get<ListBox>("HistoryList");

            ApplyLanguage(Language.ReadPreference(languageFile));
            Get<RadioButton>("LangPT").Checked += delegate { SelectLanguage("pt-BR"); };
            Get<RadioButton>("LangEN").Checked += delegate { SelectLanguage("en-US"); };
            Bind("MinimizeWindow", () => SystemCommands.MinimizeWindow(Window));
            Bind("MaximizeWindow", delegate
            {
                if (Window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(Window);
                else SystemCommands.MaximizeWindow(Window);
            });
            Bind("CloseWindow", () => SystemCommands.CloseWindow(Window));
            Window.StateChanged += delegate { UpdateCaption(); };
            Bind("ChooseSteam", ChooseFolder);
            Bind("PickFile", ChooseFile);
            Bind("Apply", Import);
            Bind("Save", SaveBackup);
            Bind("Restore", Restore);
            Bind("OpenFolder", OpenBackups);
            Get<RadioButton>("ImportTab").Checked += delegate { Run(SwitchPage); };
            Get<RadioButton>("BackupTab").Checked += delegate { Run(SwitchPage); };
            source.SelectionChanged += delegate { if (!changing) Run(ChangeSource); };
            target.SelectionChanged += delegate { if (!changing) { ReadyMessage(); UpdateButtons(); } };
            backupAccount.SelectionChanged += delegate { if (!changing) Run(delegate { ReadyMessage(); RefreshHistory(); }); };
            history.SelectionChanged += delegate { UpdateButtons(); };
            gameKeys.Click += delegate { UpdateButtons(); };
            consoleKeys.Click += delegate { UpdateButtons(); };
            Run(delegate { Load(root); });
        }

        void UpdateCaption()
        {
            bool maximized = Window.WindowState == WindowState.Maximized;
            var button = Get<Button>("MaximizeWindow");
            button.ToolTip = Language.Get(maximized ? "RestoreWindow" : "Maximize");
            AutomationProperties.SetName(button, (string)button.ToolTip);
            Get<System.Windows.Shapes.Path>("MaximizeGlyph").Data = Geometry.Parse(maximized ?
                "M0,3 H7 V10 H0 Z M3,3 V0 H10 V7 H7" : "M0,0 H10 V10 H0 Z");
        }

        void SelectLanguage(string name)
        {
            if (Language.Culture.Name == name) return;
            ApplyLanguage(name);
            try { Language.SavePreference(languageFile); }
            catch (IOException) { Status("PreferenceError", true); }
            catch (UnauthorizedAccessException) { Status("PreferenceError", true); }
            catch (System.Security.SecurityException) { Status("PreferenceError", true); }
        }

        void ApplyLanguage(string name)
        {
            Language.Apply(Window, name);
            Get<RadioButton>(Language.English ? "LangEN" : "LangPT").IsChecked = true;
            foreach (var account in accounts) account.RefreshLanguage();
            foreach (BackupEntry entry in history.Items) entry.RefreshLanguage();
            UpdateCaption();
            if (steamStatusKey != null) SetSteamStatus(steamStatusKey);
            Get<Button>("ChooseSteam").ToolTip = steamRoot ?? Language.Get("SteamFolderHint");
            UpdateSourceLabels();
            if (noticeKey != null) RenderNotice();
        }

        void SetSteamStatus(string key)
        {
            steamStatusKey = key;
            Get<TextBlock>("SteamStatus").Text = Language.Get(key, accounts.Count);
        }

        async void FindSteam(object sender, EventArgs e)
        {
            Window.ContentRendered -= FindSteam;
            if (steamRoot != null) return;
            using (var job = new CancellationTokenSource())
            {
                search = job;
                SetSteamStatus("FindingSteam");
                Status("FindingHint", false);
                try
                {
                    var token = job.Token;
                    string found = await Task.Run(() => Steam.FindFolder() ?? Steam.SearchVolumes(token), token);
                    if (!token.IsCancellationRequested) Run(delegate { Load(found); });
                }
                catch (OperationCanceledException) { }
                catch (Exception err)
                {
                    if (!job.IsCancellationRequested)
                    {
                        SetSteamStatus("SteamNotFound");
                        Status("ChooseFolderError", true, err);
                    }
                }
                finally { search = null; }
            }
        }

        void Bind(string name, Action action) { Get<Button>(name).Click += delegate { Run(action); }; }
        void Run(Action action)
        {
            try { action(); }
            catch (Exception e)
            {
                UpdateButtons();
                Status("ErrorNotice", true, e);
            }
        }

        void Status(string key, bool error, params object[] args)
        {
            noticeKey = key;
            noticeArgs = args;
            noticeError = error;
            RenderNotice();
        }

        void RenderNotice()
        {
            var notice = Get<TextBlock>("Notice");
            var args = noticeArgs.Select(arg => arg is Exception ? Language.Describe((Exception)arg) : arg).ToArray();
            notice.Text = Language.Get(noticeKey, args);
            notice.Foreground = new SolidColorBrush(noticeError ? Color.FromRgb(255, 181, 191) : Color.FromRgb(209, 196, 222));
        }

        void ReadyMessage()
        {
            if (steamRoot == null) { Status("PickFolderHint", false); return; }
            if (accounts.Count == 0) { Status("NoAccounts", false); return; }
            var processes = Process.GetProcessesByName("dota2");
            foreach (var p in processes) p.Dispose();
            if (processes.Length > 0) Status("GameRunning", false);
            else if (!BackupPage && Target == null && accounts.Count == 1 && externalPath == null)
                Status("OneAccountHelp", false);
            else Status("SyncHint", false);
        }

        void ChooseFolder()
        {
            using (var picker = new Forms.FolderBrowserDialog())
            {
                picker.Description = Language.Get("ChooseFolderDialog");
                picker.ShowNewFolderButton = false;
                if (steamRoot != null) picker.SelectedPath = steamRoot;
                var owner = new NativeOwner(new WindowInteropHelper(Window).Handle);
                if (picker.ShowDialog(owner) != Forms.DialogResult.OK) return;
                string normalized = Steam.Normalize(picker.SelectedPath);
                if (normalized == null) throw Language.Error("InvalidFolder", msg => new InvalidDataException(msg));
                Load(normalized);
                if (search != null) search.Cancel();
                Steam.Remember(normalized);
            }
        }

        sealed class NativeOwner : Forms.IWin32Window
        {
            public IntPtr Handle { get; private set; }
            public NativeOwner(IntPtr handle) { Handle = handle; }
        }

        void Load(string root)
        {
            var found = Steam.Accounts(root);
            steamRoot = root;
            accounts = found;
            externalPath = null;
            changing = true;
            try
            {
                source.ItemsSource = accounts;
                source.SelectedItem = accounts.FirstOrDefault(a => File.Exists(Path.Combine(a.GameFolder, Hotkeys.Personal))) ?? accounts.FirstOrDefault();
                backupAccount.ItemsSource = accounts;
                backupAccount.SelectedItem = Source;
                target.SelectedIndex = -1;
            }
            finally { changing = false; }
            SetSteamStatus(accounts.Count == 1 ? "AccountOne" : "AccountMany");
            Get<System.Windows.Shapes.Ellipse>("SteamDot").Opacity = accounts.Count == 0 ? 0.35 : 1;
            Get<Button>("ChooseSteam").ToolTip = root ?? Language.Get("SteamFolderHint");
            ChangeSource();
            RefreshHistory();
        }

        void SwitchPage()
        {
            Get<StackPanel>("ImportPage").Visibility = BackupPage ? Visibility.Collapsed : Visibility.Visible;
            Get<StackPanel>("BackupPage").Visibility = BackupPage ? Visibility.Visible : Visibility.Collapsed;
            ReadyMessage();
            if (BackupPage)
            {
                backupAccount.SelectedItem = Target ?? BackupAccount ?? Source ?? accounts.FirstOrDefault();
                RefreshHistory();
            }
            UpdateButtons();
        }

        void ChooseFile()
        {
            if (externalPath != null)
            {
                externalPath = null;
                ChangeSource();
                return;
            }
            var picker = new OpenFileDialog { Title = Language.Get("ChooseSourceFile"),
                Filter = Language.Get("FileFilter") };
            if (picker.ShowDialog(Window) != true) return;
            var imported = Hotkeys.ImportFile(picker.FileName);
            if (imported.Present == 0) throw Language.Error("EmptyArchive", msg => new InvalidDataException(msg));
            externalPath = picker.FileName;
            visibleSource = imported;
            ChangeSource();
        }

        void ChangeSource()
        {
            bool external = externalPath != null;
            var previous = Target;
            changing = true;
            try
            {
                target.ItemsSource = accounts.Where(a => external || a != Source).ToList();
                target.SelectedItem = target.Items.Contains(previous) ? previous : null;
                if (external && Target == null && accounts.Count == 1) target.SelectedIndex = 0;
            }
            finally { changing = false; }
            source.Visibility = external ? Visibility.Collapsed : Visibility.Visible;
            Get<Border>("FileCard").Visibility = external ? Visibility.Visible : Visibility.Collapsed;
            if (external)
            {
                Get<TextBlock>("FileTitle").Text = Path.GetFileName(externalPath);
                Get<Border>("FileCard").ToolTip = externalPath;
            }
            else
            {
                visibleSource = null;
                if (Source != null) visibleSource = Hotkeys.ReadAccount(Source);
            }
            bool hasPersonal = visibleSource != null && visibleSource.Files.ContainsKey(Hotkeys.Personal) && visibleSource.Files[Hotkeys.Personal] != null;
            int extra = visibleSource == null ? 0 : visibleSource.Files.Count(p => p.Key != Hotkeys.Personal && p.Value != null);
            gameKeys.IsEnabled = hasPersonal;
            gameKeys.IsChecked = hasPersonal;
            consoleKeys.IsEnabled = extra > 0;
            consoleKeys.IsChecked = extra > 0;
            UpdateSourceLabels();
            ReadyMessage();
            UpdateButtons();
        }

        void UpdateSourceLabels()
        {
            bool external = externalPath != null;
            Get<Button>("PickFile").Content = Language.Get(external ? "UseAccount" : "UseFile");
            if (external && visibleSource != null)
                Get<TextBlock>("FileDetails").Text = visibleSource.SteamId == null ? Language.Get("DotaProfile") : visibleSource.Name + "  ·  " + visibleSource.SteamId;
            int extra = visibleSource == null ? 0 : visibleSource.Files.Count(p => p.Key != Hotkeys.Personal && p.Value != null);
            Get<TextBlock>("GameInfo").Text = Language.Get(gameKeys.IsEnabled && visibleSource != null ? "DotaKeysInfo" : "NoProfile");
            Get<TextBlock>("ConsoleInfo").Text = Language.Get(extra == 0 ? "NoBinds" : (extra == 1 ? "ConsoleInfoOne" : "ConsoleInfoMany"), extra);
        }

        void RefreshHistory()
        {
            int unreadable;
            var entries = Hotkeys.History(Hotkeys.BackupFolder, BackupAccount, out unreadable);
            history.ItemsSource = entries;
            history.SelectedIndex = entries.Count == 0 ? -1 : 0;
            Get<StackPanel>("EmptyHistory").Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (unreadable > 0) Status("UnreadableBackups", true, unreadable);
            UpdateButtons();
        }

        void UpdateButtons()
        {
            Get<Button>("Apply").IsEnabled = Target != null && visibleSource != null && (gameKeys.IsChecked == true || consoleKeys.IsChecked == true);
            Get<Button>("Save").IsEnabled = BackupAccount != null;
            Get<Button>("Restore").IsEnabled = BackupAccount != null && history.SelectedItem is BackupEntry;
        }

        void Import()
        {
            var dest = Target;
            if (dest == null || (externalPath == null && dest == Source)) return;
            Hotkeys.RequireGameClosed();
            var current = externalPath == null ? Hotkeys.ReadAccount(Source) : visibleSource;
            var selection = current.Files.Where(p => p.Value != null && (p.Key == Hotkeys.Personal ? gameKeys.IsChecked == true : consoleKeys.IsChecked == true))
                .ToDictionary(p => p.Key, p => p.Value);
            if (selection.Count == 0) throw Language.Error("UnavailableFiles", msg => new InvalidDataException(msg));
            string backup = Hotkeys.Apply(dest, selection, Hotkeys.BackupFolder, false, Hotkeys.RequireGameClosed);
            backupAccount.SelectedItem = dest;
            Status(backup == null ? "AlreadyImported" : "Imported", false, dest.Name);
        }

        void SaveBackup()
        {
            if (BackupAccount == null) return;
            string saved = Hotkeys.SaveBackup(Hotkeys.ReadAccount(BackupAccount), Hotkeys.BackupFolder);
            RefreshHistory();
            history.SelectedItem = history.Items.Cast<BackupEntry>().FirstOrDefault(b => b.Path == saved);
            Status("BackupSaved", false, BackupAccount.Name);
        }

        void Restore()
        {
            var selected = history.SelectedItem as BackupEntry;
            if (selected == null || BackupAccount == null) return;
            Hotkeys.RequireGameClosed();
            var s = Hotkeys.ReadBackup(selected.Path);
            if (s.SteamId != BackupAccount.SteamId) throw Language.Error("WrongAccount", msg => new InvalidDataException(msg));
            if (MessageBox.Show(Window, Language.Get("RestorePrompt", selected.Title, BackupAccount.Name, s.SteamId), Language.Get("RestoreTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question,
                    MessageBoxResult.No) != MessageBoxResult.Yes) return;
            string saved = Hotkeys.Apply(BackupAccount, s.Files, Hotkeys.BackupFolder, true, Hotkeys.RequireGameClosed);
            if (externalPath == null && Source == BackupAccount) ChangeSource();
            RefreshHistory();
            Status(saved == null ? "AlreadyRestored" : "Restored", false, BackupAccount.Name);
        }

        void OpenBackups()
        {
            Directory.CreateDirectory(Hotkeys.BackupFolder);
            Process.Start(new ProcessStartInfo { FileName = Hotkeys.BackupFolder, UseShellExecute = true });
        }
    }

    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            try
            {
                var app = new Application();
                var ui = new MainWindow();
                app.Run(ui.Window);
            }
            catch (Exception e) { MessageBox.Show(e.Message, "Dota 2 Hotkeys", MessageBoxButton.OK, MessageBoxImage.Error); }
        }
    }
}
