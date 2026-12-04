namespace FmAiCommentary;

internal sealed record LiveLine(string Id, string Text, string Direction, VoiceDelivery Delivery, SpokenLine Speech,
    bool CanDeferAcrossHighlight = false)
{
    internal BackgroundFact[] QuotedBackground { get; init; } = System.Array.Empty<BackgroundFact>();
}
