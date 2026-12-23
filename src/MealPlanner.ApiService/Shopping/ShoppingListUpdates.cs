using StackExchange.Redis;

namespace MealPlanner.ApiService.Shopping;

/// <summary>
/// Tells everyone who has a week's grocery list open that it changed. It goes through Redis, so two people who are served by
/// different copies of the API still hear from each other.
/// </summary>
public sealed class ShoppingListUpdates(IConnectionMultiplexer redis)
{
    private static RedisChannel Channel(Guid planId) => RedisChannel.Literal($"groceries:{planId}");

    /// <summary>Call this after saving. It doesn't wait for Redis, because the change is saved whoever hears about it.</summary>
    public void Changed(Guid planId) =>
        redis.GetSubscriber().Publish(Channel(planId), RedisValue.EmptyString, CommandFlags.FireAndForget);

    /// <summary>Starts listening. Unsubscribe the queue when done.</summary>
    public Task<ChannelMessageQueue> ListenAsync(Guid planId) => redis.GetSubscriber().SubscribeAsync(Channel(planId));
}
