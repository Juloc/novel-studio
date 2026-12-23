using Base.Core;
using Base.Data;
using Base.Web;

namespace NovelStudio.Studio;

/// <summary>The AI as the chapter jobs use it: one order of the base per chapter (AI-01). A test puts a stand-in in its place.</summary>
public interface IChapterAi
{
    /// <summary>Starts the order inside the caller's write, or says why the AI cannot be used (off, not allowed, one is running already).</summary>
    ValueTask<Result<Guid>> StartAsync(SqlTx tx, Guid person, int calls, CancellationToken ct);

    /// <summary>One call of the order. Throws <see cref="JobLaterException"/> when the AI is used up for now or away; the job lets it through.</summary>
    Task<Result<string>> AskAsync(Guid order, string purpose, string system, string text, CancellationToken ct, int maxTokens = ChapterAi.AnswerTokens);

    Task FinishAsync(Guid order, CancellationToken ct);
}

/// <summary>The AI of the base: <see cref="AiOrders"/> and <see cref="HubAi.InOrder"/>. Neither the prompt nor the chapter is ever written to a log.</summary>
public sealed class ChapterAi(AiOrders orders, HubAi ai) : IChapterAi
{
    public const string FiguresPurpose = "novel.figures", LabelPurpose = "novel.label", TranslatePurpose = "novel.translate", OrderPurpose = "novel.chapter";

    /// <summary>How long an answer may be unless the caller says otherwise.</summary>
    public const int AnswerTokens = 4096;

    public static AiPurpose[] Purposes =>
    [
        new(TranslatePurpose, AiPurposeKind.Text, "Ein Kapitel übersetzen", "Translate a chapter"),
        new(FiguresPurpose, AiPurposeKind.Text, "Figuren eines Kapitels finden", "Find the figures of a chapter"),
        new(LabelPurpose, AiPurposeKind.Text, "Sprecher und Stimmung bestimmen", "Decide speaker and mood"),
    ];

    public ValueTask<Result<Guid>> StartAsync(SqlTx tx, Guid person, int calls, CancellationToken ct) => orders.StartAsync(tx, person, OrderPurpose, calls, ct);

    public Task<Result<string>> AskAsync(Guid order, string purpose, string system, string text, CancellationToken ct, int maxTokens = AnswerTokens) =>
        ai.InOrder(order).AskAsync(purpose, system, text, maxTokens: maxTokens, ct: ct);

    public Task FinishAsync(Guid order, CancellationToken ct) => orders.FinishAsync(order, ct);
}
