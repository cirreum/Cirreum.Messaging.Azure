namespace Cirreum.Messaging.Tests;

using Azure.Messaging.ServiceBus;
using Cirreum.Messaging.Health;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Diagnostics.HealthChecks;

public class AzureServiceBusReceiverTests {

	private const string TestConnectionString =
		"Endpoint=sb://unit-tests.servicebus.windows.net/;SharedAccessKeyName=test;SharedAccessKey=dGVzdEtleQ==";

	[Fact]
	public async Task No_message_is_null() {
		var receiver = Substitute.For<ServiceBusReceiver>();
		receiver.ReceiveMessageAsync(Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>()).Returns((ServiceBusReceivedMessage)null!);
		receiver.PeekMessageAsync(Arg.Any<long?>(), Arg.Any<CancellationToken>()).Returns((ServiceBusReceivedMessage)null!);
		var queue = new AzureServiceBusQueueReceiver("orders.v1", receiver);
		var subscription = new AzureServiceBusSubscriptionReceiver("notices.v1", "api", receiver);

		(await queue.ReceiveMessageAsync()).Should().BeNull();
		(await queue.PeekMessageAsync()).Should().BeNull();
		(await subscription.ReceiveMessageAsync()).Should().BeNull();
		(await subscription.PeekMessageAsync()).Should().BeNull();
	}

	[Fact]
	public async Task A_received_message_has_its_subject() {
		var receiver = Substitute.For<ServiceBusReceiver>();
		receiver.ReceiveMessageAsync(Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>())
			.Returns(ServiceBusModelFactory.ServiceBusReceivedMessage(subject: "order.created"));
		receiver.PeekMessageAsync(Arg.Any<long?>(), Arg.Any<CancellationToken>())
			.Returns(ServiceBusModelFactory.ServiceBusReceivedMessage());
		var queue = new AzureServiceBusQueueReceiver("orders.v1", receiver);

		(await queue.ReceiveMessageAsync())!.Subject.Should().Be("order.created");
		(await queue.PeekMessageAsync())!.Subject.Should().BeEmpty();
	}

	[Fact]
	public void Two_clients_never_share_a_receiver() {
		var first = new AzureServiceBusClient(new ServiceBusClient(TestConnectionString));
		var second = new AzureServiceBusClient(new ServiceBusClient(TestConnectionString));

		var a = (AzureServiceBusQueueReceiver)first.UseQueueReceiver("orders.v1");
		var b = (AzureServiceBusQueueReceiver)second.UseQueueReceiver("orders.v1");

		a.Receiver.Should().NotBeSameAs(b.Receiver);
	}

	[Fact]
	public void A_receiver_is_kept_open_and_reused_for_the_life_of_the_client() {
		var client = new AzureServiceBusClient(new ServiceBusClient(TestConnectionString));

		var first = (AzureServiceBusQueueReceiver)client.UseQueueReceiver("orders.v1");
		var again = (AzureServiceBusQueueReceiver)client.UseQueueReceiver("orders.v1");

		again.Receiver.Should().BeSameAs(first.Receiver);
		first.Receiver.IsClosed.Should().BeFalse();
	}

	[Fact]
	public async Task Disposing_the_client_closes_its_receivers_and_refuses_new_ones() {
		var client = new AzureServiceBusClient(new ServiceBusClient(TestConnectionString));
		var receiver = (AzureServiceBusQueueReceiver)client.UseQueueReceiver("orders.v1");

		await client.DisposeAsync();

		receiver.Receiver.IsClosed.Should().BeTrue();
		client.EntityCount.Should().Be(0);
		((Action)(() => client.UseQueueReceiver("orders.v1"))).Should().Throw<ObjectDisposedException>();
	}

	[Fact]
	public async Task Each_instance_has_its_own_health_result() {
		using var cache = new MemoryCache(new MemoryCacheOptions());
		var options = new AzureServiceBusHealthCheckOptions {
			CachedResultTimeout = TimeSpan.FromMinutes(1),
			Queues = [new() { QueueName = "orders.v1" }]
		};
		var healthy = Substitute.For<IMessagingClient>();
		healthy.UseQueue(Arg.Any<string>()).Returns(Substitute.For<IMessagingQueue>());
		var failing = Substitute.For<IMessagingClient>();
		failing.UseQueue(Arg.Any<string>()).Returns(_ => throw new InvalidOperationException("namespace unreachable"));
		var context = new HealthCheckContext {
			Registration = new("servicebus", Substitute.For<IHealthCheck>(), HealthStatus.Unhealthy, null)
		};

		var first = await new AzureServiceBusHealthCheck("one", healthy, false, cache, options).CheckHealthAsync(context);
		var second = await new AzureServiceBusHealthCheck("two", failing, false, cache, options).CheckHealthAsync(context);

		first.Status.Should().Be(HealthStatus.Healthy);
		second.Status.Should().NotBe(HealthStatus.Healthy);
	}

	[Fact]
	public async Task A_cancelled_health_check_reports_the_cancellation() {
		using var cache = new MemoryCache(new MemoryCacheOptions());
		using var check = new AzureServiceBusHealthCheck(
			"default", Substitute.For<IMessagingClient>(), false, cache, new() { CachedResultTimeout = TimeSpan.FromMinutes(1) });

		var act = () => check.CheckHealthAsync(new HealthCheckContext(), new CancellationToken(canceled: true));

		await act.Should().ThrowAsync<OperationCanceledException>();
	}

}
