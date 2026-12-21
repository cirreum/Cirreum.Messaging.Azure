# Cirreum.Messaging.Azure v2 → v3 Migration

## Why v3

v3 is the package's move to .NET 11 and to the `Cirreum.Messaging` 3.0 contract. It also keeps senders and receivers
for the life of the client, so a consumer's receiver is no longer closed under it.

## Breaking Changes — Find/Replace Table

| Removed or changed | Replace with |
|---|---|
| `net10.0` | `net11.0`. A `net10.0` application stays on 2.x. |
| `received.DeferMessageAsync()` | `client.UseClient<ServiceBusClient>(…)` and the Service Bus receiver's `DeferMessageAsync` |
| A null check on the result of `ReceiveMessageAsync` that never matched | Works as written: the result is null when there is no message |

## New Capabilities

- `Subject` on received and peeked messages.

## Migration Walkthrough

1. **Target `net11.0`** and use the .NET 11 SDK.
2. **Follow the `Cirreum.Messaging` v3 migration guide.**
3. **Remove workarounds for a closed receiver,** such as asking for the receiver again after `ObjectDisposedException`.

## What Didn't Change

- Configuration, connection values, credentials and health check options.
- `UseQueue`, `UseQueueSender`, `UseQueueReceiver`, `UseTopic`, `UseSubscription` and receiver tuning.

## Downstream Package Impact

A package built on this one moves to `net11.0` with a major of its own.
