using System.Net;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Base.Data;
using Base.Ui;
using Base.Web;
using Base.Web.Notifications;
using Base.Web.Settings;
using Npgsql;

namespace NovelStudio.Studio;

/// <summary>
/// Told after a write of a job or of the worker changed where chapters stand: the pages the person has open ask again (the live stream), and the bell rings once when an audio play is
/// ready, has failed for good, or waits for the person at its new figures. Call it after the commit. It never fails the work that called it.
/// </summary>
public sealed class ChapterNews(NpgsqlDataSource db, LiveHub live, Notifier notifier, SettingsStore settings, TextCatalog texts, ILogger<ChapterNews> log)
{
    public static string Topic(Guid person) => "chapters:" + person;

    public async Task TellAsync(Guid story, CancellationToken ct)
    {
        try
        {
            var owner = await db.ScalarAsync<Guid?>("select user_id from stories where id = $1", ct, story);
            if (owner is not { } person) return;
            live.PublishRegion(Topic(person), "list");
            live.PublishRegion(Topic(person), "chapter");
            var ended = await db.QueryAsync("""
                update chapters set told = state where story_id = $1 and state in ('done', 'failed', 'checking') and told is distinct from state returning id, title, state
                """, static r => (Id: r.GetGuid(0), Title: r.GetString(1), State: r.GetString(2)), ct, story);
            if (ended.Count == 0) return;
            var words = texts.For(await LanguageAsync(person, ct));
            foreach (var chapter in ended)
            {
                var (kind, title, level) = chapter.State switch
                {
                    Words.Done => ("novel.ready", "news.ready", "ok"),
                    Words.Checking => ("novel.figures", "news.figures", "info"),
                    _ => ("novel.failed", "news.failed", "danger"),
                };
                await notifier.SendAsync(person, new NotificationDraft(kind, Say(words, title), chapter.Title, "/chapters/" + chapter.Id, level, "chapter:" + chapter.Id.ToString("N")), ct);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning("The news of a chapter could not be told ({Type}).", e.GetType().Name);
        }
    }

    // the person's own choice, else the installation's; "system" and nothing are German
    private async Task<string?> LanguageAsync(Guid person, CancellationToken ct)
    {
        var mine = (await settings.GetAllAsync(person, ct)).GetValueOrDefault("lang");
        var all = (await settings.GetInstanceAsync(ct)).GetValueOrDefault(SettingRules.DefaultLanguageKey);
        return Word(mine) is { } own && own != "system" ? own : Word(all);
    }

    private static string? Word(string? json)
    {
        try { return json is null ? null : JsonSerializer.Deserialize<string>(json); }
        catch (JsonException) { return null; }
    }

    private static string Say(TextSet words, string key) => WebUtility.HtmlDecode(Encoding.UTF8.GetString(words.Get(key)));
}
