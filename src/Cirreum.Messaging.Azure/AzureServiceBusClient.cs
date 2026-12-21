namespace Cirreum.Messaging;

using Azure.Messaging.ServiceBus;
using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;

internal sealed class AzureServiceBusClient(
	ServiceBusClient client)
	: IMessagingClient
	, IAsyncDisposable {

	private const string Queue_Sender_Prefix = "sender_queue_";
	private const string Queue_Receiver_Prefix = "receiver_queue_";
	private const string Topic_Sender_Prefix = "sender_topic_";
	private const string Subscription_Receiver_Prefix = "receiver_subscription_";

	// Senders and receivers live as long as this client, as Azure recommends: a receiver that a consumer streams from
	// must not be closed under it. Each client has its own, so two instances never share one.
	private readonly ConcurrentDictionary<string, Lazy<IAsyncDisposable>> _entities = new(StringComparer.Ordinal);
	private volatile bool _disposed;

	// Receiver tuning is creation-time-only, and receivers are kept by name — so the
	// tuning recorded at a name's first request is that name's identity for the client's
	// lifetime, and later requests must agree rather than silently receiving an instance
	// tuned differently than they asked.
	private readonly ConcurrentDictionary<string, ReceiverTuning?> _receiverTunings = [];

	internal int EntityCount => this._entities.Count;

	private void EnsureConsistentTuning(string cacheKey, string display, ReceiverTuning? requested) {
		var normalized = requested is { IsEmpty: true } ? null : requested;
		var recorded = _receiverTunings.GetOrAdd(cacheKey, normalized);
		if (!Equals(recorded, normalized)) {
			throw new InvalidOperationException(
				$"Receiver '{display}' was already requested with different tuning " +
				$"(first: {Describe(recorded)}; now: {Describe(normalized)}). Receivers are " +
				"kept by name and tuning applies at creation only, so every request for " +
				"the same receiver must carry the same tuning.");
		}
	}

	private static string Describe(ReceiverTuning? tuning) =>
		tuning is null ? "none" : $"PrefetchCount={tuning.PrefetchCount?.ToString() ?? "broker default"}";
	private T GetOrCreate<T>(string key, Func<T> factory) where T : class, IAsyncDisposable {
		ObjectDisposedException.ThrowIf(this._disposed, this);
		return (T)this._entities.GetOrAdd(key, _ => new Lazy<IAsyncDisposable>(() => factory())).Value;
	}

	public async ValueTask DisposeAsync() {
		this._disposed = true;
		foreach (var key in this._entities.Keys) {
			if (this._entities.TryRemove(key, out var entity) && entity.IsValueCreated) {
				await entity.Value.DisposeAsync();
			}
		}
	}

	// Direct Access
	/// <inheritdoc/>
	public Task UseClient<T>(Func<T, Task> handler) {
		if (client is not T tclient) {
			throw new InvalidOperationException($"T Type {typeof(T).Name}' is unsupported.");
		}
		return handler(tclient);
	}


	// Sender/Receiver Factories
	/// <inheritdoc/>
	public IMessagingQueue UseQueue(string queue) {
		ArgumentException.ThrowIfNullOrEmpty(queue);
		return new AzureServiceBusQueue(
			this.UseQueueSender(queue),
			this.UseQueueReceiver(queue));
	}
	/// <inheritdoc/>
	public IMessagingQueueSender UseQueueSender(string queue) {
		ArgumentException.ThrowIfNullOrEmpty(queue);
		var sender = this.GetOrCreate(
			Queue_Sender_Prefix + queue,
			() => client.CreateSender(queue));
		return new AzureServiceBusQueueSender(queue, sender);
	}
	/// <inheritdoc/>
	public IMessagingQueueReceiver UseQueueReceiver(string queue) =>
		this.UseQueueReceiverCore(queue, tuning: null);

	/// <inheritdoc/>
	public IMessagingQueueReceiver UseQueueReceiver(string queue, ReceiverTuning tuning) {
		ArgumentNullException.ThrowIfNull(tuning);
		return this.UseQueueReceiverCore(queue, tuning);
	}

	private IMessagingQueueReceiver UseQueueReceiverCore(string queue, ReceiverTuning? tuning) {
		ArgumentException.ThrowIfNullOrEmpty(queue);
		var cacheKey = Queue_Receiver_Prefix + queue;
		this.EnsureConsistentTuning(cacheKey, $"queue:{queue}", tuning);
		var receiver = this.GetOrCreate(
			cacheKey,
			() => CreateReceiverOptions(tuning) is { } options
				? client.CreateReceiver(queue, options)
				: client.CreateReceiver(queue));
		return new AzureServiceBusQueueReceiver(queue, receiver);
	}

	private static ServiceBusReceiverOptions? CreateReceiverOptions(ReceiverTuning? tuning) =>
		tuning?.PrefetchCount is { } prefetch
			? new ServiceBusReceiverOptions { PrefetchCount = prefetch }
			: null;
	/// <inheritdoc/>
	public IMessagingTopicSender UseTopic(string topic) {
		ArgumentException.ThrowIfNullOrEmpty(topic);
		var sender = this.GetOrCreate(
			Topic_Sender_Prefix + topic,
			() => client.CreateSender(topic));
		return new AzureServiceBusTopicSender(topic, sender);
	}
	/// <inheritdoc/>
	public IMessagingSubscriptionReceiver UseSubscription(string topic, string subscription) =>
		this.UseSubscriptionCore(topic, subscription, tuning: null);

	/// <inheritdoc/>
	public IMessagingSubscriptionReceiver UseSubscription(string topic, string subscription, ReceiverTuning tuning) {
		ArgumentNullException.ThrowIfNull(tuning);
		return this.UseSubscriptionCore(topic, subscription, tuning);
	}

	private IMessagingSubscriptionReceiver UseSubscriptionCore(string topic, string subscription, ReceiverTuning? tuning) {
		ArgumentException.ThrowIfNullOrEmpty(topic);
		ArgumentException.ThrowIfNullOrEmpty(subscription);
		var cacheKey = $"{Subscription_Receiver_Prefix}{topic}_{subscription}";
		this.EnsureConsistentTuning(cacheKey, $"subscription:{topic}/{subscription}", tuning);
		var receiver = this.GetOrCreate(
			cacheKey,
			() => CreateReceiverOptions(tuning) is { } options
				? client.CreateReceiver(topic, subscription, options)
				: client.CreateReceiver(topic, subscription));
		return new AzureServiceBusSubscriptionReceiver(topic, subscription, receiver);
	}

}