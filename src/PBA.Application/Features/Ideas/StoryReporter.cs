using PBA.Domain.Entities;

namespace PBA.Application.Features.Ideas;

/// <summary>Who told PBA about a story: one of its feeds, or an outside sender such as another project.</summary>
public sealed record StoryReporter(string Key, string Name, Guid? IdeaSourceId)
{
    public const string ManualSender = "Manual";

    public static StoryReporter FromFeed(IdeaSource source) =>
        new($"feed:{source.Id}", source.Name, source.Id);

    public static StoryReporter FromSender(string? name)
    {
        var sender = string.IsNullOrWhiteSpace(name) ? ManualSender : name.Trim();
        return new($"sender:{sender.ToLowerInvariant()}", sender, null);
    }
}
