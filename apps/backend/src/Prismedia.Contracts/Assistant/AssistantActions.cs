namespace Prismedia.Contracts.Assistant;

/// <summary>One title an assistant proposal would change.</summary>
/// <param name="EntityId">The Entity the action applies to.</param>
/// <param name="Kind">Entity kind code.</param>
/// <param name="Title">Display title at the time of the proposal.</param>
/// <param name="Detail">Short context such as the series and episode number.</param>
public sealed record AssistantProposalTarget(Guid EntityId, string Kind, string Title, string? Detail);

/// <summary>
/// The values an action applies. Only the fields its action uses are set.
/// </summary>
/// <param name="Watched">For <c>set-watched</c>: watched (true) or unwatched (false).</param>
/// <param name="Favorite">For <c>set-favorite</c>: add (true) or remove (false).</param>
/// <param name="Rating">For <c>rate</c>: stars 1 to 5, or null to clear.</param>
/// <param name="CollectionId">For <c>add-to-collection</c>: an existing collection of the person's.</param>
/// <param name="CollectionTitle">For <c>add-to-collection</c>: the collection's title, or the title of the one to create.</param>
public sealed record AssistantProposalValues(
    bool? Watched = null,
    bool? Favorite = null,
    int? Rating = null,
    Guid? CollectionId = null,
    string? CollectionTitle = null);

/// <summary>
/// A change the assistant proposed. Nothing happens until the person who ran the chat approves
/// it, and approval applies it through the same checks an ordinary button goes through.
/// </summary>
/// <param name="Id">Proposal id.</param>
/// <param name="RunId">The run that proposed it.</param>
/// <param name="Action">Code from <c>AssistantActionKind</c>.</param>
/// <param name="Summary">One line describing the change.</param>
/// <param name="Targets">The titles it changes.</param>
/// <param name="Values">What it sets.</param>
/// <param name="Status">Code from <c>AssistantProposalStatus</c>.</param>
/// <param name="Result">What happened once decided, such as a failure reason.</param>
public sealed record AssistantProposalView(
    Guid Id,
    Guid RunId,
    string Action,
    string Summary,
    IReadOnlyList<AssistantProposalTarget> Targets,
    AssistantProposalValues Values,
    string Status,
    string? Result);

/// <summary>Approve or decline a proposal.</summary>
/// <param name="Approve">True applies the change; false declines it.</param>
public sealed record DecideAssistantProposalRequest(bool Approve);
