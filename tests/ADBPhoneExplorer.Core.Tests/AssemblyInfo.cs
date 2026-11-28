using Xunit;

// Localization is global state, so the tests run sequentially.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
