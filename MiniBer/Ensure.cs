/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
namespace MiniBer
{
    /// <summary>
    /// Checks on the arguments of a method, written once for all the frameworks the library is
    /// built for: the newer ones have methods for them, the older ones don't.
    /// </summary>
    internal static class Ensure
    {
        /// <exception cref="ArgumentNullException">The argument is null.</exception>
        internal static void NotNull(object? argument, string name)
        {
#if NET6_0_OR_GREATER
            ArgumentNullException.ThrowIfNull(argument, name);
#else
            if (argument == null)
            {
                throw new ArgumentNullException(name);
            }
#endif
        }

        /// <exception cref="ArgumentOutOfRangeException">The argument is less than zero.</exception>
        internal static void NotNegative(int argument, string name)
        {
#if NET8_0_OR_GREATER
            ArgumentOutOfRangeException.ThrowIfNegative(argument, name);
#else
            if (argument < 0)
            {
                throw new ArgumentOutOfRangeException(name);
            }
#endif
        }
    }
}
