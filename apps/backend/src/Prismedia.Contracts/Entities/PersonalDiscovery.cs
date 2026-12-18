namespace Prismedia.Contracts.Entities;

/// <summary>A personal suggestion with its explanation and the titles that support it.</summary>
public sealed record PersonalDiscoveryShelf(string Title, IReadOnlyList<EntityThumbnail> Items);

/// <summary>Nonempty shelves derived from one viewer's opinions and visible catalog.</summary>
public sealed record PersonalDiscovery(IReadOnlyList<PersonalDiscoveryShelf> Shelves);
