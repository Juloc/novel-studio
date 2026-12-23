using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;

namespace NovelStudio.Speaker;

internal static class Program
{
    /// <summary>The version of the app, without "+commit": it is compared exactly with what the app says.</summary>
    private static readonly string Version = (typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0").Split('+')[0];

    [STAThread]
    private static int Main(string[] args)
    {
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

        if (Argument(args, "--pictures") is { } pictures) return Start(app => Pictures.Make(app, pictures));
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
        return Start(app => Run(app, folders, installation, instance, texts, address, args.Contains("--background")));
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
        // OK and Cancel, a question, Cancel chosen already
        if (!quiet && Native.MessageBoxW(0, texts.UninstallQuestion, "Novel Studio", 0x1 | 0x20 | 0x100) != 1) return 1;
        if (!instance.Take(TimeSpan.Zero))
        {
            instance.Tell("quit");
            if (!instance.Take(TimeSpan.FromSeconds(20))) return 1;
        }
        using (var world = new World(folders, installation))
        {
            var controller = new Controller(folders, world.Services, texts, world.Log, Environment.MachineName, Version, folders.Exe);
            controller.RecoverMove();
            var where = controller.Folders;       // before disconnecting forgets a drive that is not there
            controller.DisconnectAsync().GetAwaiter().GetResult();
            installation.Remove(where);
        }
        if (!quiet) _ = Native.MessageBoxW(0, texts.UninstallDone, "Novel Studio", 0x40);
        return 0;
    }

    /// <summary>Avalonia with its loop; <paramref name="ready"/> builds what is shown once it is there.</summary>
    private static int Start(Action<App> ready) =>
        AppBuilder.Configure(() => new App(ready)).UsePlatformDetect().StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);

    private static void Run(App app, Folders folders, Installation installation, Instance instance, Texts texts, string? address, bool background)
    {
        var world = new World(folders, installation);
        var controller = new Controller(folders, world.Services, texts, world.Log, Environment.MachineName, Version, folders.Exe);
        var window = new MainWindow(texts);
        Tray? tray = null;

        void Open()
        {
            window.Show();
            window.WindowState = WindowState.Normal;
            window.Activate();
        }
        void Later(Action action) => Avalonia.Threading.Dispatcher.UIThread.Post(action);
        async void Quit()
        {
            await controller.StopAsync();
            tray!.Dispose();
            world.Dispose();
            app.Quit();
        }
        async void Disconnect()
        {
            await controller.DisconnectAsync();
            Open();
        }

        tray = new Tray(app, texts, Open,
            () =>
            {
                if (controller.Settings.Paused) controller.Resume();
                else controller.Pause();
            },
            chapter => _ = controller.SpeakNowAsync(chapter),
            () => installation.Autostart, on => installation.Autostart = on, Disconnect, Quit);
        void Show(View view)
        {
            window.Show(view);
            tray.Show(TrayView.Of(texts, view, controller.Connected, controller.Settings.Paused));
        }
        controller.Changed += _ => Later(() => Show(controller.Current));
        controller.Updated += () => Later(() =>
        {
            instance.Dispose();
            var start = new ProcessStartInfo(folders.Exe) { UseShellExecute = false };
            start.ArgumentList.Add("--after");
            start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (!window.IsVisible) start.ArgumentList.Add("--background");
            Process.Start(start);
            Quit();
        });
        window.Pressed += typed => controller.Press(typed);
        window.ChangeAddress += controller.ChangeAddress;
        window.OpenApp += controller.OpenApp;
        window.FolderPicked += controller.PickFolder;
        window.SpeakNow += chapter => _ = controller.SpeakNowAsync(chapter);
        window.GamesFirst += controller.SetGamesFirst;
        window.Autostart += controller.SetAutostart;
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.IsVisibleProperty) controller.Visible = window.IsVisible;
        };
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

        controller.UseAddress(address);
        controller.Start();
        Show(controller.Current);
        if (!background || !controller.Connected) Open();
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
            var testData = Environment.GetEnvironmentVariable("NOVEL_STUDIO_SPEAKER_DATA");
            var pc = new Pc();
            Services = new Services(new Dpapi(), pc, _processes, new Downloader(_http), Sources.Public,
                open, on => installation.Autostart = on, address => new AppClient(address), new Display())
            {
                WorkerFolder = overridden,
                PrepareFolder = folder =>
                {
                    if (folder.Equals(folders.Data, StringComparison.OrdinalIgnoreCase)) Directory.CreateDirectory(folder);
                    else FolderRules.Protect(folder);
                },
                Folders = FolderRules.Windows(folders.Install),
                // a test puts nothing at the top of a real drive
                Suggest = testData is null ? () => FolderRules.Suggest(pc.Drives()) : () => Path.Combine(testData, "drive"),
                AutostartOn = () => installation.Autostart,
            };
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
