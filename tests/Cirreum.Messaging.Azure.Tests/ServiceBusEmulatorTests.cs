namespace Cirreum.Messaging.Tests;

using Azure.Messaging.ServiceBus;

/// <summary>
/// Covers what only a broker can show: what survives a real AMQP round trip, and the settlement of messages.
/// </summary>
public sealed class ServiceBusEmulatorTests(ServiceBusEmulatorFixture emulator)
	: IClassFixture<ServiceBusEmulatorFixture>, IAsyncLifetime {

	private static readonly TimeSpan ShortWait = TimeSpan.FromSeconds(2);

	private AzureServiceBusClient _client = null!;

	public async Task InitializeAsync() {
		this._client = new AzureServiceBusClient(emulator.CreateServiceBusClient());
		await Drain(this._client.UseQueueReceiver(ServiceBusEmulatorFixture.Queue));
		await Drain(this._client.UseSubscription(ServiceBusEmulatorFixture.Topic, ServiceBusEmulatorFixture.Subscription));
	}

	public async Task DisposeAsync() => await this._client.DisposeAsync();

	private static async Task Drain(IMessagingQueueReceiver receiver) {
		while (await receiver.ReceiveMessageAsync(ShortWait) is { } message) {
			await message.CompleteMessageAsync();
		}
	}

	private static async Task Drain(IMessagingSubscriptionReceiver receiver) {
		while (await receiver.ReceiveMessageAsync(ShortWait) is { } message) {
			await message.CompleteMessageAsync();
		}
	}

	[Fact]
	public async Task System_and_application_properties_come_back_apart_with_their_values() {
		var outbound = new OutboundMessage("hello")
			.WithId("m-1")
			.WithCorrelationId("c-1")
			.WithSubject("order.created")
			.WithSystemProperty("cirreum.origin", "node-1");
		outbound.ApplicationProperties["tenant"] = 42;

		await this._client.UseQueueSender(ServiceBusEmulatorFixture.Queue).PublishMessageAsync(outbound);
		var received = await this._client.UseQueueReceiver(ServiceBusEmulatorFixture.Queue).ReceiveMessageAsync(TimeSpan.FromSeconds(10));

		received.Should().NotBeNull();
		received!.Id.Should().Be("m-1");
		received.CorrelationId.Should().Be("c-1");
		received.Subject.Should().Be("order.created");
		received.ContentString.Should().Be("hello");
		received.SystemProperties.Should().Equal(new Dictionary<string, string> { ["cirreum.origin"] = "node-1" });
		received.ApplicationProperties.Should().ContainKey("tenant").WhoseValue.Should().Be(42);
		received.ApplicationProperties.Keys.Should().NotContain("cirreum.origin");
		await received.CompleteMessageAsync();
	}

	[Fact]
	public async Task An_empty_queue_receives_and_peeks_null() {
		var receiver = this._client.UseQueueReceiver(ServiceBusEmulatorFixture.Queue);

		(await receiver.ReceiveMessageAsync(ShortWait)).Should().BeNull();
		(await receiver.PeekMessageAsync()).Should().BeNull();
	}

	[Fact]
	public async Task An_abandoned_message_is_delivered_again() {
		await this._client.UseQueueSender(ServiceBusEmulatorFixture.Queue).PublishMessageAsync(new OutboundMessage("again"));
		var receiver = this._client.UseQueueReceiver(ServiceBusEmulatorFixture.Queue);

		var first = await receiver.ReceiveMessageAsync(TimeSpan.FromSeconds(10));
		await first!.AbandonMessageAsync();
		var second = await receiver.ReceiveMessageAsync(TimeSpan.FromSeconds(10));

		second!.Id.Should().Be(first.Id);
		second.DeliveryCount.Should().Be(2);
		await second.CompleteMessageAsync();
	}

	[Fact]
	public async Task A_dead_lettered_message_reaches_the_dead_letter_queue_with_its_reason() {
		await this._client.UseQueueSender(ServiceBusEmulatorFixture.Queue).PublishMessageAsync(new OutboundMessage("poison").WithId("dl-1"));
		var received = await this._client.UseQueueReceiver(ServiceBusEmulatorFixture.Queue).ReceiveMessageAsync(TimeSpan.FromSeconds(10));

		await received!.DeadLetterMessageAsync("bad-format", "The content is not JSON.");

		ServiceBusReceivedMessage? dead = null;
		await this._client.UseClient<ServiceBusClient>(async client => {
			await using var deadLetters = client.CreateReceiver(
				ServiceBusEmulatorFixture.Queue,
				new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter, ReceiveMode = ServiceBusReceiveMode.ReceiveAndDelete });
			// The emulator can answer an empty dead-letter queue at once and move the message there a moment later.
			var deadline = DateTime.UtcNow.AddSeconds(15);
			while (dead is null && DateTime.UtcNow < deadline) {
				dead = await deadLetters.ReceiveMessageAsync(TimeSpan.FromSeconds(1));
			}
		});
		dead.Should().NotBeNull();
		dead!.MessageId.Should().Be("dl-1");
		dead.DeadLetterReason.Should().Be("bad-format");
	}

	[Fact]
	public async Task A_completed_message_is_gone() {
		await this._client.UseQueueSender(ServiceBusEmulatorFixture.Queue).PublishMessageAsync(new OutboundMessage("once"));
		var receiver = this._client.UseQueueReceiver(ServiceBusEmulatorFixture.Queue);

		await (await receiver.ReceiveMessageAsync(TimeSpan.FromSeconds(10)))!.CompleteMessageAsync();

		(await receiver.ReceiveMessageAsync(ShortWait)).Should().BeNull();
	}

	[Fact]
	public async Task A_topic_message_reaches_its_subscription() {
		await this._client.UseTopic(ServiceBusEmulatorFixture.Topic)
			.BroadcastMessageAsync(new OutboundMessage("notice").WithSubject("notice.sent"));

		var received = await this._client
			.UseSubscription(ServiceBusEmulatorFixture.Topic, ServiceBusEmulatorFixture.Subscription)
			.ReceiveMessageAsync(TimeSpan.FromSeconds(10));

		received!.Subject.Should().Be("notice.sent");
		received.ContentString.Should().Be("notice");
		await received.CompleteMessageAsync();
	}

	[Fact]
	public async Task A_stream_receives_what_is_sent() {
		var sender = this._client.UseQueueSender(ServiceBusEmulatorFixture.Queue);
		await sender.PublishMessagesAsync([new OutboundMessage("a"), new OutboundMessage("b"), new OutboundMessage("c")]);
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
		var contents = new List<string>();

		await foreach (var message in this._client.UseQueueReceiver(ServiceBusEmulatorFixture.Queue).ReceiveMessagesStreamAsync(timeout.Token)) {
			contents.Add(message.ContentString);
			await message.CompleteMessageAsync();
			if (contents.Count == 3) {
				break;
			}
		}

		contents.Should().BeEquivalentTo(["a", "b", "c"]);
	}

}
