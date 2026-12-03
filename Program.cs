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

        public MainWindow(string root)
        {
            using (var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Load(stream);
            using (var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("app.ico"))
                Window.Icon = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            source = Get<ComboBox>("Source");
            target = Get<ComboBox>("Target");
            backupAccount = Get<ComboBox>("BackupAccount");
            gameKeys = Get<CheckBox>("GameKeys");
            consoleKeys = Get<CheckBox>("ConsoleKeys");
            history = Get<ListBox>("HistoryList");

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

        async void FindSteam(object sender, EventArgs e)
        {
            Window.ContentRendered -= FindSteam;
            if (steamRoot != null) return;
            using (var job = new CancellationTokenSource())
            {
                search = job;
                Get<TextBlock>("SteamStatus").Text = "Buscando Steam…";
                Status("Buscando a instalação da Steam. Você também pode escolher a pasta.", false);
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
                        Get<TextBlock>("SteamStatus").Text = "Steam não localizada";
                        Status("Escolha a pasta da Steam. " + err.Message, true);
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
                Status("Não foi possível concluir. " + e.Message, true);
            }
        }

        void Status(string message, bool error)
        {
            var notice = Get<TextBlock>("Notice");
            notice.Text = message;
            notice.Foreground = new SolidColorBrush(error ? Color.FromRgb(255, 173, 145) : Color.FromRgb(188, 199, 193));
        }

        void ReadyMessage()
        {
            if (steamRoot == null) { Status("Selecione a pasta da Steam para encontrar suas contas.", false); return; }
            if (accounts.Count == 0) { Status("Abra o Dota 2 uma vez na conta desejada e selecione a pasta da Steam novamente.", false); return; }
            var processes = Process.GetProcessesByName("dota2");
            foreach (var p in processes) p.Dispose();
            if (processes.Length > 0) Status("Dota 2 aberto. Feche o jogo antes de importar ou restaurar.", false);
            else if (!BackupPage && Target == null && accounts.Count == 1 && externalPath == null)
                Status("Para importar nesta conta, escolha Usar arquivo. Para salvar as hotkeys, abra Backups.", false);
            else Status("Aguarde a sincronização da Steam antes de alterar as hotkeys.", false);
        }

        void ChooseFolder()
        {
            using (var picker = new Forms.FolderBrowserDialog())
            {
                picker.Description = "Escolha a pasta de instalação da Steam ou a subpasta userdata.";
                picker.ShowNewFolderButton = false;
                if (steamRoot != null) picker.SelectedPath = steamRoot;
                var owner = new NativeOwner(new WindowInteropHelper(Window).Handle);
                if (picker.ShowDialog(owner) != Forms.DialogResult.OK) return;
                string normalized = Steam.Normalize(picker.SelectedPath);
                if (normalized == null) throw new InvalidDataException("Escolha a pasta da Steam que contém userdata.");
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
            Get<TextBlock>("SteamStatus").Text = accounts.Count == 1 ? "1 conta com Dota" : accounts.Count + " contas com Dota";
            Get<System.Windows.Shapes.Ellipse>("SteamDot").Opacity = accounts.Count == 0 ? 0.35 : 1;
            Get<Button>("ChooseSteam").ToolTip = root ?? "Localizar a instalação da Steam";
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
            var picker = new OpenFileDialog { Title = "Escolher hotkeys de origem",
                Filter = "Hotkeys do Dota 2 (*.zip;*.lst)|*.zip;*.lst|Backup do aplicativo (*.zip)|*.zip|Perfil de hotkeys (*.lst)|*.lst" };
            if (picker.ShowDialog(Window) != true) return;
            var imported = Hotkeys.ImportFile(picker.FileName);
            if (imported.Present == 0) throw new InvalidDataException("Este backup registra a ausência de arquivos. Use a aba Backups para restaurar esse estado na conta original.");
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
            Get<Button>("PickFile").Content = external ? "Usar conta" : "Usar arquivo…";
            source.Visibility = external ? Visibility.Collapsed : Visibility.Visible;
            Get<Border>("FileCard").Visibility = external ? Visibility.Visible : Visibility.Collapsed;
            if (external)
            {
                Get<TextBlock>("FileTitle").Text = Path.GetFileName(externalPath);
                Get<TextBlock>("FileDetails").Text = visibleSource.SteamId == null ? "Perfil de hotkeys do Dota 2" : visibleSource.Name + "  ·  " + visibleSource.SteamId;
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
            Get<TextBlock>("GameInfo").Text = hasPersonal ? "Habilidades, itens e teclas por herói." : "Perfil de hotkeys indisponível nesta origem.";
            Get<TextBlock>("ConsoleInfo").Text = extra > 0 ? "Comandos adicionais atribuídos a teclas  ·  " + extra + (extra == 1 ? " arquivo" : " arquivos") : "Nenhum arquivo de binds nesta origem.";
            ReadyMessage();
            UpdateButtons();
        }

        void RefreshHistory()
        {
            int unreadable;
            var entries = Hotkeys.History(Hotkeys.BackupFolder, BackupAccount, out unreadable);
            history.ItemsSource = entries;
            history.SelectedIndex = entries.Count == 0 ? -1 : 0;
            Get<StackPanel>("EmptyHistory").Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (unreadable > 0) Status(unreadable + " backup(s) ilegível(is). Abra a pasta para conferir.", true);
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
            if (selection.Count == 0) throw new InvalidDataException("Nenhum arquivo selecionado está disponível na origem.");
            string backup = Hotkeys.Apply(dest, selection, Hotkeys.BackupFolder, false, Hotkeys.RequireGameClosed);
            backupAccount.SelectedItem = dest;
            Status(backup == null ? "A conta de destino já usa as hotkeys selecionadas." :
                "Hotkeys importadas em " + dest.Name + ". O backup anterior está na aba Backups.", false);
        }

        void SaveBackup()
        {
            if (BackupAccount == null) return;
            string saved = Hotkeys.SaveBackup(Hotkeys.ReadAccount(BackupAccount), Hotkeys.BackupFolder);
            RefreshHistory();
            history.SelectedItem = history.Items.Cast<BackupEntry>().FirstOrDefault(b => b.Path == saved);
            Status("Backup de " + BackupAccount.Name + " salvo. Use Abrir pasta dos backups para levar o ZIP a outro PC.", false);
        }

        void Restore()
        {
            var selected = history.SelectedItem as BackupEntry;
            if (selected == null || BackupAccount == null) return;
            Hotkeys.RequireGameClosed();
            var s = Hotkeys.ReadBackup(selected.Path);
            if (s.SteamId != BackupAccount.SteamId) throw new InvalidDataException("O backup pertence a outra conta.");
            if (MessageBox.Show(Window, "Restaurar o backup de " + selected.Title + " em " + BackupAccount.Name + " (" + s.SteamId +
                    ")?\n\nO aplicativo vai salvar as hotkeys atuais antes de restaurar.", "Restaurar hotkeys", MessageBoxButton.YesNo, MessageBoxImage.Question,
                    MessageBoxResult.No) != MessageBoxResult.Yes) return;
            string saved = Hotkeys.Apply(BackupAccount, s.Files, Hotkeys.BackupFolder, true, Hotkeys.RequireGameClosed);
            if (externalPath == null && Source == BackupAccount) ChangeSource();
            RefreshHistory();
            Status(saved == null ? "A conta já está com as hotkeys deste backup." : "Hotkeys de " + BackupAccount.Name + " restauradas.", false);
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
