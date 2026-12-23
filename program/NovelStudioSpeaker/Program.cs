using System.Diagnostics;
using System.Reflection;
using Microsoft.Win32;

namespace NovelStudio.Speaker;

internal static class Program
{
    /// <summary>The version of the app, without "+commit": it is compared exactly with what the app says.</summary>
    private static readonly string Version = (typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0").Split('+')[0];

    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var texts = Texts.ForSystem();

        // for tests: folders of one's own; then nothing is written into Windows, and a worker of one's own can be given
        var testData = Environment.GetEnvironmentVariable("NOVEL_STUDIO_SPEAKER_DATA");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var folders = new Folders(testData ?? Path.Combine(local, "NovelStudioSpeaker"),
            Environment.GetEnvironmentVariable("NOVEL_STUDIO_SPEAKER_HOME") ?? (testData is null ? Path.Combine(local, "Programs", "NovelStudioSpeaker") : Path.Combine(testData, "program")));
        var installation = new Installation(folders, testData is not null, texts);
        using var instance = new Instance(folders);
        var own = Environment.ProcessPath!;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => new Log(folders.Logs).Write("crashed: " + e.ExceptionObject);

        if (Argument(args, "--pictures") is { } pictures) return Pictures.Make(pictures);
        if (args.Contains("--uninstall")) return Uninstall(folders, installation, instance, texts, args.Contains("--quiet") && testData is not null);
        if (int.TryParse(Argument(args, "--after"), out var before)) WaitFor(before);

        var address = Address.FromFileName(own) ?? Address.Parse(Argument(args, "--address"));
        if (!string.Equals(Path.GetFullPath(own), Path.GetFullPath(folders.Exe), StringComparison.OrdinalIgnoreCase))
            return Install(folders, installation, instance, own, address, args);

        if (!instance.Take(TimeSpan.Zero))
        {
            if (address is not null) instance.Tell("address " + address);
            instance.Tell("show");
            return 0;
        }
        Updater.Tidy(folders.Exe);
        if (Directory.Exists(folders.Cache)) File.Delete(Path.Combine(folders.Cache, "update.exe"));
        installation.Register(Version);
        Run(folders, installation, instance, texts, address, args.Contains("--background"));
        return 0;
    }

    private static string? Argument(string[] args, string name)
    {
        var at = Array.IndexOf(args, name);
        return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
    }

    private static void WaitFor(int process)
    {
        try
        {
            using var other = Process.GetProcessById(process);
            other.WaitForExit(30_000);
        }
        catch (ArgumentException) { /* already gone */ }
    }

    /// <summary>Started from somewhere else (the download): put the program in its place, start it there and end.</summary>
    private static int Install(Folders folders, Installation installation, Instance instance, string own, string? address, string[] args)
    {
        var same = File.Exists(folders.Exe) && new FileInfo(folders.Exe).Length == new FileInfo(own).Length && File.ReadAllBytes(folders.Exe).AsSpan().SequenceEqual(File.ReadAllBytes(own));
        if (!instance.Take(TimeSpan.Zero))
        {
            if (same)
            {
                if (address is not null) instance.Tell("address " + address);
                instance.Tell("show");
                return 0;
            }
            instance.Tell("quit");
            if (!instance.Take(TimeSpan.FromSeconds(20))) return 1;
        }
        Directory.CreateDirectory(folders.Install);
        if (!same) File.Copy(own, folders.Exe, true);
        installation.Register(Version);
        instance.Dispose();
        var start = new ProcessStartInfo(folders.Exe) { UseShellExecute = false, WorkingDirectory = folders.Install };
        if (address is not null)
        {
            start.ArgumentList.Add("--address");
            start.ArgumentList.Add(address);
        }
        if (args.Contains("--background")) start.ArgumentList.Add("--background");
        Process.Start(start);
        return 0;
    }

    private static int Uninstall(Folders folders, Installation installation, Instance instance, Texts texts, bool quiet)
    {
        if (!quiet && MessageBox.Show(texts.UninstallQuestion, "Novel Studio", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return 1;
        if (!instance.Take(TimeSpan.Zero))
        {
            instance.Tell("quit");
            if (!instance.Take(TimeSpan.FromSeconds(20))) return 1;
        }
        using (var world = new World(folders, installation))
        {
            var controller = new Controller(folders, world.Services, texts, world.Log, Environment.MachineName, Version, folders.Exe);
            controller.DisconnectAsync().GetAwaiter().GetResult();
        }
        installation.Remove();
        if (!quiet) MessageBox.Show(texts.UninstallDone, "Novel Studio", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return 0;
    }

    private static void Run(Folders folders, Installation installation, Instance instance, Texts texts, string? address, bool background)
    {
        using var world = new World(folders, installation);
        var controller = new Controller(folders, world.Services, texts, world.Log, Environment.MachineName, Version, folders.Exe);
        using var icon = Draw.TrayIcon(SystemInformation.SmallIconSize.Width * 2);
        using var window = new MainWindow(texts, icon);
        _ = window.Handle;          // so that other threads can hand over to it from the start
        using var context = new ApplicationContext();
        Tray? tray = null;

        void Open()
        {
            window.Show();
            window.WindowState = FormWindowState.Normal;
            window.Activate();
        }
        void Later(Action action)
        {
            if (!window.IsDisposed) window.BeginInvoke(action);
        }
        async void Quit()
        {
            await controller.StopAsync();
            context.ExitThread();
        }
        async void Disconnect()
        {
            await controller.DisconnectAsync();
            Open();
        }

        tray = new Tray(texts, icon, Open,
            () =>
            {
                if (controller.Settings.Paused) controller.Resume();
                else controller.Pause();
            },
            () => installation.Autostart, on => installation.Autostart = on, Disconnect, Quit);
        void Show(View view)
        {
            window.Show(view);
            tray.Show(view, controller.Connected, controller.Settings.Paused);
        }
        controller.Changed += _ => Later(() => Show(controller.Current));
        controller.Updated += () => Later(() =>
        {
            instance.Dispose();
            var start = new ProcessStartInfo(folders.Exe) { UseShellExecute = false };
            start.ArgumentList.Add("--after");
            start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (!window.Visible) start.ArgumentList.Add("--background");
            Process.Start(start);
            Quit();
        });
        window.Pressed += typed => controller.Press(typed: typed);
        instance.Listen(told => Later(() =>
        {
            if (told == "quit") Quit();
            else if (told == "show") Open();
            else if (told.StartsWith("address ", StringComparison.Ordinal) && Address.Parse(told[8..]) is { } other && other != controller.Settings.Address)
            {
                controller.StopAsync().ContinueWith(_ => Later(() =>
                {
                    controller.UseAddress(other);
                    controller.Start();
                }), TaskScheduler.Default);
            }
        }));
        SystemEvents.UserPreferenceChanged += Theme;
        void Theme(object sender, UserPreferenceChangedEventArgs e) => Later(() => window.Theme(Native.SystemIsDark()));

        controller.UseAddress(address);
        controller.Start();
        Show(controller.Current);
        if (!background || !controller.Connected) Open();
        Application.Run(context);
        SystemEvents.UserPreferenceChanged -= Theme;
        tray.Dispose();
    }

    /// <summary>The real world behind the controller.</summary>
    private sealed class World : IDisposable
    {
        private readonly HttpClient _http = Downloader.Client();
        private readonly Processes _processes = new();

        public World(Folders folders, Installation installation)
        {
            Log = new Log(folders.Logs);
            var overridden = Environment.GetEnvironmentVariable("NOVEL_STUDIO_SPEAKER_DATA") is not null ? Environment.GetEnvironmentVariable("NOVEL_STUDIO_SPEAKER_WORKER") : null;
            // a test has no browser of its own to hand the address to: it is written down instead
            Action<string> open = Environment.GetEnvironmentVariable("NOVEL_STUDIO_SPEAKER_DATA") is { } test
                ? url => File.WriteAllText(Path.Combine(test, "open-url.txt"), url)
                : Native.Open;
            Services = new Services(new UserProtector(), new Pc(), _processes, new Downloader(_http), Sources.Public,
                open, on => installation.Autostart = on, address => new AppClient(address)) { WorkerFolder = overridden };
        }

        public Services Services { get; }
        public Log Log { get; }

        public void Dispose()
        {
            _processes.Dispose();
            _http.Dispose();
        }
    }
}
