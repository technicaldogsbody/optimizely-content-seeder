using System.ComponentModel.DataAnnotations;
using EPiServer.Core;
using EPiServer.DataAnnotations;

namespace TechnicalDogsbody.Optimizely.ContentSeeder.Demo.ContentTypes;

/// <summary>
/// A block that holds other shared blocks in its own content area. Seeded with a block's <c>contentAreaAssignments</c>.
/// </summary>
[ContentType(
    DisplayName = "Card Carousel Block",
    GUID = "a1b2c3d4-0001-0000-0000-000000000040",
    Description = "A row of cards, held in a content area of the block.",
    GroupName = "Demo")]
public class CardCarouselBlock : BlockData
{
    [CultureSpecific]
    [Display(Name = "Heading", Order = 10)]
    public virtual string? Heading { get; set; }

    [Display(Name = "Cards", Order = 20)]
    public virtual ContentArea? Cards { get; set; }
}
