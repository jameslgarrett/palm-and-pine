namespace MealPlanner.Domain.Auth;

/// <summary>
/// A phone or browser on which somebody turned notifications on. It belongs to their account, not to a household, and is
/// deleted with it. The device made all of this up itself, and can stop it without asking us.
/// </summary>
public sealed class NotificationDevice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string UserId { get; set; }

    /// <summary>Where the browser's maker takes in messages for this device. A secret: it is in no answer, log or trace.</summary>
    public required string Address { get; set; }

    // What a message is encrypted with, so that the browser's maker passes it on without being able to read it.
    public required string PublicKey { get; set; }
    public required string Secret { get; set; }

    /// <summary>The app's own address, as this device opened it. Browser makers want to know who sends them messages.</summary>
    public required string Site { get; set; }
    public DateTimeOffset AddedAt { get; set; }
}

/// <summary>What this copy of the app signs its messages with. A device only takes messages with the signature it was set up with.</summary>
public sealed class NotificationKey
{
    public int Id { get; set; }   // always 1: there is one
    public required string PublicKey { get; set; }
    public required string PrivateKey { get; set; }
}
