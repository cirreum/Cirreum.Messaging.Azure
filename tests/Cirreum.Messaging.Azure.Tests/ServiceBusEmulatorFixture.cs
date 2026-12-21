namespace Cirreum.Messaging.Tests;

using Azure.Messaging.ServiceBus;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

/// <summary>
/// A Service Bus emulator for the broker tests, with the queue and topic of <c>EmulatorConfig.json</c>: the one
/// <c>SERVICEBUS_TEST_CONNECTION</c> names, or an emulator and SQL Edge started with Docker on their own network and
/// a free port, and removed afterwards.
/// </summary>
public sealed class ServiceBusEmulatorFixture : IAsyncLifetime {

	public const string Queue = "cirreum.tests.v1";
	public const string Topic = "cirreum.tests.topic.v1";
	public const string Subscription = "all";

	// The emulator's documented development key.
	private const string EmulatorKey = "SAS_KEY_VALUE";

	private readonly List<string> _containers = [];
	private string? _network;

	public string ConnectionString { get; private set; } = "";

	public async Task InitializeAsync() {
		var configured = Environment.GetEnvironmentVariable("SERVICEBUS_TEST_CONNECTION");
		if (!string.IsNullOrWhiteSpace(configured)) {
			this.ConnectionString = configured;
			return;
		}

		var port = FreePort();
		var password = $"Cirreum!{Guid.NewGuid():N}"[..24] + "Aa1";
		var config = Path.Combine(AppContext.BaseDirectory, "EmulatorConfig.json");
		this._network = $"cirreum-sb-{Guid.NewGuid():N}";
		await Docker($"network create {this._network}");

		this._containers.Add((await Docker(
			$"run -d --network {this._network} --network-alias sqledge " +
			$"-e ACCEPT_EULA=Y -e \"MSSQL_SA_PASSWORD={password}\" mcr.microsoft.com/azure-sql-edge:latest")).Trim());
		var emulator = (await Docker(
			$"run -d --network {this._network} -p 127.0.0.1:{port}:5672 " +
			$"-v \"{config}:/ServiceBus_Emulator/ConfigFiles/Config.json\" " +
			$"-e SQL_SERVER=sqledge -e \"MSSQL_SA_PASSWORD={password}\" -e ACCEPT_EULA=Y " +
			"mcr.microsoft.com/azure-messaging/servicebus-emulator:latest")).Trim();
		this._containers.Add(emulator);

		var deadline = DateTime.UtcNow.AddMinutes(3);
		while (true) {
			var log = await Docker($"logs {emulator}", allowFailure: true);
			if (log.Contains("Emulator Service is Successfully Up", StringComparison.OrdinalIgnoreCase)) {
				break;
			}
			var running = (await Docker($"inspect -f {{{{.State.Running}}}} {emulator}", allowFailure: true)).Trim();
			if (running == "false" || DateTime.UtcNow > deadline) {
				var reason = log.Split('\n').FirstOrDefault(line => line.Contains("Error occured", StringComparison.OrdinalIgnoreCase))?.Trim();
				throw new InvalidOperationException(
					$"The Service Bus emulator did not start: {reason ?? "no error in its log within three minutes"}");
			}
			await Task.Delay(1000);
		}

		this.ConnectionString =
			$"Endpoint=sb://localhost:{port};SharedAccessKeyName=RootManageSharedAccessKey;" +
			$"SharedAccessKey={EmulatorKey};UseDevelopmentEmulator=true;";
	}

	public ServiceBusClient CreateServiceBusClient() => new(this.ConnectionString);

	public async Task DisposeAsync() {
		foreach (var container in this._containers) {
			await Docker($"rm -f {container}", allowFailure: true);
		}
		if (this._network is not null) {
			await Docker($"network rm {this._network}", allowFailure: true);
		}
	}

	private static async Task<string> Docker(string arguments, bool allowFailure = false) {
		using var process = Process.Start(new ProcessStartInfo("docker", arguments) {
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false
		}) ?? throw new InvalidOperationException("Docker could not be started. Set SERVICEBUS_TEST_CONNECTION or install Docker.");
		var output = process.StandardOutput.ReadToEndAsync();
		var error = process.StandardError.ReadToEndAsync();
		await process.WaitForExitAsync();
		if (process.ExitCode != 0 && !allowFailure) {
			throw new InvalidOperationException(
				$"docker {arguments.Split(' ')[0]} failed: {await error}. Set SERVICEBUS_TEST_CONNECTION or start Docker.");
		}
		return await output + await error;
	}

	private static int FreePort() {
		using var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		return ((IPEndPoint)listener.LocalEndpoint).Port;
	}

}
