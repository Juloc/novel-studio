using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Ui;
using Base.Web;
using Base.Web.Settings;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace NovelStudio;

/// <summary>
/// The app's own part: its definition (id, name, roles with their permissions, places, guided setup) and the four calls of the base. Everything else (the data sources,
/// the accounts, the door, the guard, the headers, the texts) is the base's.
/// </summary>
public static class NovelStudioHost
{
    public const string AppIdValue = "novel-studio";

    public static MigrationSet Migrations => MigrationSet.FromAssembly(typeof(NovelStudioHost).Assembly, "novel-studio");

    /// <summary>The app's definition. The roles and their permissions are the one table of SEC-03; the role "admin" holds every permission and names none.</summary>
    public static BaseAppOptions Options => new(AppIdValue, "Novel Studio", typeof(NovelStudioHost).Assembly)
    {
        Migrations = [Migrations],
        Description = new Localized("Paste a chapter and listen to it as an audio play.", "Ein Kapitel einfügen und als Hörspiel hören."),
        Icon = "headphones",
        // the chapters are made by jobs; the worker on the PC comes through its own door (docs/PIPELINE.md)
        UsesJobs = true,
        // each person: a chapter with new figures waits for them (on by default)
        // and who translates a chapter in another language: the program on their PC (free, the default) or the AI
        Settings = [SettingRule.Bool(Studio.Words.WaitSetting, SettingScope.Person), SettingRule.OneOf(Studio.Words.TranslateSetting, SettingScope.Person, Studio.Words.ByPc, Studio.Words.ByClaude)],
        Doors = [Studio.WorkerDoor.Door],
        // the one right of the program on the PC, allowed by a person on base's consent page (docs/PROGRAM.md)
        Connect = new ConnectOptions { Scopes = [new ConnectScope(Studio.Speakers.Scope, "connect.scope.speak")] },
        // the guided setup: what the installation needs once (the AI, large AI jobs, the program on the PC) and the person's own switch of the AI. Nothing of it stops the work: a chapter is read by the
        // narrator while the AI is off, and waits while the program on the PC is away.
        Setup =
        [
            new("ai-connect", new Localized("Connect the AI", "Die KI verbinden"), new Localized("The AI finds out who says each sentence. Without it the narrator reads everything, and you can give the sentences to figures by hand.", "Die KI findet heraus, wer welchen Satz sagt. Ohne sie liest der Erzähler alles, und du verteilst die Sätze selbst an Figuren."), "/settings/connections", true,
                async call => (await call.Run(call.Service<ReadAiState>(), default)) is { Ok: true } ai && ai.Value.Configured),
            new("ai-orders", new Localized("Allow large AI jobs", "Große KI-Aufträge erlauben"), new Localized("A whole chapter is one large job for the AI. Switch this on so that it may be done.", "Ein ganzes Kapitel ist für die KI ein großer Auftrag. Schalte das ein, damit sie ihn ausführen darf."), "/settings/worker", true,
                async call => (await call.Service<SettingsStore>().GetInstanceAsync(call.Ct)).TryGetValue("ai.order_calls", out var calls) && calls != "0"),
            new("speaker", new Localized("Connect the speaking program", "Das Sprechprogramm verbinden"), new Localized("The sound is made by a program on a Windows PC with a graphics card. Download it, open it and allow the connection in the browser.", "Den Ton macht ein Programm auf einem Windows-PC mit Grafikkarte. Lade es herunter, öffne es und erlaube im Browser die Verbindung."), "/settings/worker", true,
                async call => (await call.Run(call.Service<Studio.ReadSpeakers>(), default)) is { Ok: true } programs && programs.Value.Any(p => p.Seen is not null)),
            new("ai-on", new Localized("Switch the AI on for you", "Die KI für dich einschalten"), new Localized("Each person decides whether the AI may read their chapters.", "Jede Person entscheidet selbst, ob die KI ihre Kapitel lesen darf."), "/settings/ai", true,
                async call => (await call.Run(call.Service<ReadAiState>(), default)) is { Ok: true } ai && ai.Value.Enabled)
            { Scope = SetupScope.Person, Permission = Studio.Words.WritePermission, Applies = async call => (await call.Run(call.Service<ReadAiState>(), default)) is { Ok: true } ai && ai.Value.Configured },
        ],
        // the settings: the list of areas at the left, the chosen section beside it (UI-12)
        SettingsBeside = true,
        // the menu: the chapters, and the settings at the foot (and in the person menu)
        Places =
        [
            new("/", "nav.chapters", "headphones", Studio.Words.ReadPermission),
            new("/settings", "settings.title", "sliders", Permissions.Session, Foot: true),
            new("/settings/translation", "translate.title", "globe", Permissions.Session, SettingsGroup: "settings.group.person", SubKey: "translate.sub"),
            new("/settings/worker", "worker.title", "cpu", Studio.Words.WorkerPermission, SettingsGroup: "settings.group.system", SubKey: "worker.sub"),
        ],
        Roles =
        [
            new(Roles.Admin, new Localized("Administrator", "Administration")),
            new("member", new Localized("Member", "Mitglied"), [Studio.Words.ReadPermission, Studio.Words.WritePermission]),
            new("viewer", new Localized("Viewer", "Leser"), [Studio.Words.ReadPermission]),
        ],
    };

    /// <summary>
    /// Makes the app. The connection string comes from the setting BASE_DB. <paramref name="configure"/> lets a test change the host (for example the test server); <paramref name="options"/> lets it
    /// change the app's definition (a place of the menu that only some roles may open).
    /// </summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null, Func<BaseAppOptions, BaseAppOptions>? options = null)
    {
        var builder = WebApplication.CreateSlimBuilder(args);
        configure?.Invoke(builder);
        AddStudio(builder.Services, builder.Configuration);
        builder.AddBase(options is null ? Options : options(Options));
        var app = builder.Build();
        app.UseBase();
        app.MapBase();
        Studio.WorkerDoor.Map(app);
        Studio.SoundRoutes.Map(app);
        Studio.ProgramRoutes.Map(app);
        // "your chapters moved on": the pages of a person ask again (ChapterNews publishes after the committed writes of the jobs and the worker)
        app.MapLiveStream("/api/live/chapters", Studio.Words.ReadPermission, caller => Studio.ChapterNews.Topic(caller.UserId));
        // the page of the speaking program asks again when a program sends its state
        app.MapLiveStream("/api/live/speakers", Studio.Words.WorkerPermission, _ => Studio.Speakers.Topic);
        return app;
    }

    // from a chapter to an audio play: the files, the AI (a test may have put a stand-in there already), the four jobs and the sweep of the files
    private static void AddStudio(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new Studio.StudioFiles(Path.Combine(configuration["BASE_DATA"] ?? "data", "novel")));
        services.TryAddSingleton<Studio.IChapterAi, Studio.ChapterAi>();
        // the program on the PC that the image carries beside the app (docs/PROGRAM.md); a build without it has none
        services.TryAddSingleton(new Studio.SpeakerProgram(Path.Combine(AppContext.BaseDirectory, "program", "NovelStudioSpeaker.exe")));
        services.AddAiPurposes(Studio.ChapterAi.Purposes);
        services.AddSingleton<IJobHandler, Studio.TranslateJob>();
        services.AddSingleton<IJobHandler, Studio.SplitJob>();
        services.AddSingleton<IJobHandler, Studio.FiguresJob>();
        services.AddSingleton<IJobHandler, Studio.LabelJob>();
        services.AddSingleton<Studio.ChapterNews>();
        services.AddHostedService<Studio.StudioSweep>();
    }

    /// <summary>Brings the schema up to date, writes the setup code to the log while there is no account, then starts.</summary>
    public static async Task StartAsync(WebApplication app)
    {
        await app.StartBaseAsync();
        await app.StartAsync();
    }
}

public static class NovelStudioProgram
{
    public static async Task Main(string[] args)
    {
        // two helpers for a throwaway installation, throwaway data only: a person with a real password hash and known one-time codes, and the code of the moment for a made-up secret
        if (args is ["seed-person", var name, var password, var secret, var recoveryPrefix, var count]) { await NovelStudioTools.SeedPersonAsync(name, password, secret, recoveryPrefix, int.Parse(count)); return; }
        if (args is ["code", var key]) { Console.WriteLine(NovelStudioTools.CodeNow(key)); return; }

        var app = NovelStudioHost.Build(args);
        await NovelStudioHost.StartAsync(app);
        await app.WaitForShutdownAsync();
    }
}

/// <summary>
/// What a throwaway installation needs to sign in for real: a person whose password is hashed by the base's own hasher, a made-up authenticator secret, and many one-time recovery
/// codes (a code of the app works once per 30 seconds, so a measurement of twenty sign-ins could not use it). Never a real person: the values come from the script.
/// </summary>
internal static class NovelStudioTools
{
    public static async Task SeedPersonAsync(string name, string password, string secret, string recoveryPrefix, int count)
    {
        var app = NovelStudioHost.Build([]);
        await app.StartBaseAsync();
        var users = app.Services.GetRequiredService<UserStore>();
        var hasher = app.Services.GetRequiredService<PasswordHasher>();
        var codes = Enumerable.Range(1, count).Select(i => RecoveryCodes.Hash($"{recoveryPrefix}-{i:0000}"));
        await users.CreateAsync(name, await hasher.HashAsync(password), secret, confirmed: true, codes, [Roles.Admin], replacePending: false);
    }

    public static string CodeNow(string secret) => Totp.Hotp(Base32.Decode(secret), TimeProvider.System.GetUtcNow().ToUnixTimeSeconds() / Totp.StepSeconds);
}
