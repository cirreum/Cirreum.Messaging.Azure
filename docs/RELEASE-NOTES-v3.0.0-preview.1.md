# Cirreum.Messaging.Azure 3.0.0-preview.1 — Azure Service Bus on .NET 11

The first preview of Cirreum.Messaging.Azure 3.0.0: the package's move to .NET 11 and to the `Cirreum.Messaging` 3.0
contract.

## What's in this preview

**Targets `net11.0`,** on `Cirreum.Messaging` 3.0.0-preview.1 and `Cirreum.ServiceProvider` 2.0.0-preview.1. `net10.0`
applications stay on 2.x.

**Consumers keep their receiver.** Senders and receivers were kept in a memory cache and closed after 30 minutes
without a request. A consumer that streams from one receiver never asks again, so its stream failed. They now live as
long as the client, and each instance has its own.

**No message is null.** `ReceiveMessageAsync` and `PeekMessageAsync` return null when there is no message, as
documented, rather than a wrapper around null.

**The 3.0 contract.** `Subject` on received messages; `DeferMessageAsync` removed in favour of the Service Bus client.

**Each instance has its own health result.**

## Compatibility

Breaking: see [MIGRATION-v3.md](MIGRATION-v3.md). This is a prerelease; the 3.0.0 surface may still change before GA.

## See also

- [MIGRATION-v3.md](MIGRATION-v3.md)
- [CHANGELOG.md](CHANGELOG.md) — `[Unreleased]` collects every 3.0.0 change across the previews.
