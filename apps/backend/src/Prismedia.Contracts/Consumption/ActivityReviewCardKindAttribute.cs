using System.Reflection;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Prismedia.Domain.Entities;

namespace Prismedia.Contracts.Consumption;

/// <summary>Names the <see cref="ActivityReviewCardKind"/> a card record is sent as.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ActivityReviewCardKindAttribute(ActivityReviewCardKind kind) : Attribute {
    #region Static Variables

    private static readonly Lazy<IReadOnlyList<JsonDerivedType>> Cards = new(() => typeof(ActivityReviewCard).Assembly.GetTypes()
        .Where(type => type.BaseType == typeof(ActivityReviewCard))
        .Select(type => (Type: type, type.GetCustomAttribute<ActivityReviewCardKindAttribute>()?.Kind))
        .OrderBy(card => card.Kind)
        .Select(card => new JsonDerivedType(card.Type, card.Kind?.ToCode()
            ?? throw new InvalidOperationException($"{card.Type.Name} does not say which review card it is.")))
        .ToArray());

    #endregion

    #region Variables

    /// <summary>Kind sent as the card's discriminator.</summary>
    public ActivityReviewCardKind Kind { get; } = kind;

    #endregion

    #region Actions - Serialization

    /// <summary>Lets the serializer and the API description see every card record behind the base type.</summary>
    public static void ConfigurePolymorphism(JsonTypeInfo typeInfo) {
        if (typeInfo.Type != typeof(ActivityReviewCard)) return;
        typeInfo.PolymorphismOptions = new JsonPolymorphismOptions { TypeDiscriminatorPropertyName = "kind" };
        foreach (var card in Cards.Value) typeInfo.PolymorphismOptions.DerivedTypes.Add(card);
    }

    #endregion
}
