namespace MiniBer.UnitTests
{
    /// <summary>
    /// Arrays written in place in the tests.
    /// </summary>
    internal static class Arr
    {
        internal static T[] Of<T>(params T[] items) => items;
    }
}
