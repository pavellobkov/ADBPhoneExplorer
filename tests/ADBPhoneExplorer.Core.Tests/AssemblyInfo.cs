using Xunit;

// Локализация — глобальное состояние, поэтому тесты выполняются последовательно.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
