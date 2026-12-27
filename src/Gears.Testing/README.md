# Gears.Testing

Tests for [Gears.Framework](https://github.com/TernaryTech-io/Gears.Framework) storage providers. They check what
every `IStorageProvider` has to do: exact round trips, ranges, paged listings, deletes and refused writes.

Reference it from an [xUnit v3](https://xunit.net) test project, and derive from `StorageProviderTestsBase`:

```csharp
using Gears.Data;
using Gears.Data.Tests;

public sealed class MyStorageTests : StorageProviderTestsBase
{
    // Empty when each test starts.
    protected override IStorageProvider Storage { get; } = new MyStorageProvider();

    // Well formed for this storage, but the id of nothing in it.
    protected override string UnknownId => "missing";
}
```

It's published with Gears.Framework and has the same version.

## License

[Mozilla Public License 2.0](https://github.com/TernaryTech-io/Gears.Framework/blob/main/LICENSE). Copyright
2026-present Ternary Technology, LLC.
