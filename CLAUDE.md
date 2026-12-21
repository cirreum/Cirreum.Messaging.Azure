# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Development Commands

- **Build**: `dotnet build Cirreum.Messaging.Azure.slnx --configuration Release`
- **Restore**: `dotnet restore Cirreum.Messaging.Azure.slnx`
- **Pack**: `dotnet pack Cirreum.Messaging.Azure.slnx --configuration Release --output ./artifacts`
- **Test**: `dotnet test tests/Cirreum.Messaging.Azure.Tests.slnx --configuration Release`
- **Solution File**: `Cirreum.Messaging.Azure.slnx` (Visual Studio solution format; tests live in their own `tests/Cirreum.Messaging.Azure.Tests.slnx`, never in the main slnx)

## Project Structure

This is a .NET 11.0 class library — the Azure Service Bus provider for the Cirreum Messaging track (implements the `Cirreum.Messaging` broker abstractions):

- `src/Cirreum.Messaging.Azure/` - Main library containing the Azure Service Bus implementation
- `tests/Cirreum.Messaging.Azure.Tests/` - Unit tests (mapping, client, health checks, DI composition) and broker tests against the Service Bus emulator (`ServiceBusEmulatorTests`): the fixture starts the emulator and SQL Edge with Docker on a private network and removes them afterwards, or uses `SERVICEBUS_TEST_CONNECTION`; the emulator's queue and topic are in `EmulatorConfig.json` (lock durations must be at least one minute)
- `build/` - MSBuild configuration files for packaging, versioning, and CI/CD
- `docs/` - CHANGELOG (Keep a Changelog 1.1.0) and BACKLOG (deferred work)
- `.github/workflows/publish.yml` - Automated NuGet publishing workflow

## Architecture Overview

**Core Pattern**: Service Provider Registration with Auto-Discovery
- `AzureServiceBusRegistrar` implements the Cirreum ServiceProvider pattern
- Instances configured under `Cirreum:Messaging:Providers:Azure:Instances` are auto-registered as **keyed** `IMessagingClient` services (DI key = instance key)
- Manual registration also available via the `AddAzureMessagingClient` extension overloads
- Connection resolution order: `Name` via `ConnectionStrings` (incl. Key Vault-backed config) → inline `ConnectionString` → fully qualified namespace value connects with `DefaultAzureCredential`

**Key Components**:
- `AzureServiceBusClient`: Main client wrapper; keeps its senders and receivers for its own lifetime, one set per instance
- `IMessagingClient` abstraction (from `Cirreum.Messaging`): queue, topic, and subscription factories plus `UseClient<T>` native escape hatch
- Health checks: validation for queues, topics, and subscriptions with configurable caching
- Configuration: `AzureServiceBusInstanceSettings` with connection settings and client options

**Messaging Patterns**:
- **Queues**: Point-to-point via `UseQueue` / `UseQueueSender` / `UseQueueReceiver`
- **Topics/Subscriptions**: Pub/sub via `UseTopic` / `UseSubscription`
- **Message model**: `OutboundMessage` on the send side; on the receive side the `AzureServiceBus*ReceivedMessage` / `*PeekedMessage` wrappers expose content, properties, and the broker ack model (`Complete` / `Abandon` / `DeadLetter` / `RenewLock`); deferral is reached through `UseClient<ServiceBusClient>`

**Caching Strategy**:
- Senders/receivers are kept for the client's lifetime and closed when it is disposed; a receiver a consumer streams from is never closed under it
- Health check results cached per instance (60s success, 30s failure) with jitter

## Dependencies

Managed in `src/Cirreum.Messaging.Azure/Cirreum.Messaging.Azure.csproj` (see the csproj for current versions):

- `Azure.Messaging.ServiceBus` - Azure SDK
- `Azure.Identity` - Authentication (`DefaultAzureCredential` for namespace connections)
- `Cirreum.Messaging` - Broker abstractions this package implements
- `Cirreum.ServiceProvider` - Service provider registration pattern

## Code Conventions

Based on `.editorconfig`:
- **Target Framework**: .NET 11.0 with latest C# language version
- **Nullable**: Enabled throughout
- **Tabs**: 4-space indentation with tabs
- **Usings**: Inside namespace, implicit usings enabled
- **Naming**: PascalCase for types/methods, interfaces prefixed with 'I'
- **Properties**: this. qualification required for properties/methods/events

## Build Configuration

- **CI Detection**: Automatically detects Azure DevOps, GitHub Actions, or generic CI
- **Local Development**: Uses version 1.0.100-rc by default
- **Packaging**: Configured for NuGet with SourceLink, icon, and metadata
- **InternalsVisibleTo**: Test projects have access to internals (local builds only)
