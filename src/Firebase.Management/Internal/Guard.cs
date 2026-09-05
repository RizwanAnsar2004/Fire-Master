using System;

namespace Firebase.Management.Internal
{
    /// <summary>
    /// Shared input-validation helpers for public method entry points. Resolves BUG-002
    /// (see .system-tester run reports): most public methods accepted null/empty strings
    /// with no guard, so a caller's mistake surfaced as a confusing downstream error (or, for
    /// required fields silently dropped by <c>NullValueHandling.Ignore</c>, no error at all)
    /// instead of a clear, immediate, typed exception naming the actual bad argument.
    /// </summary>
    internal static class Guard
    {
        /// <summary>Throws <see cref="ArgumentNullException"/> for <c>null</c>, or <see cref="ArgumentException"/> for an empty string.</summary>
        public static void NotNullOrEmpty(string? value, string paramName)
        {
            if (value is null)
            {
                throw new ArgumentNullException(paramName);
            }
            if (value.Length == 0)
            {
                throw new ArgumentException("Value cannot be empty.", paramName);
            }
        }

        /// <summary>Throws <see cref="ArgumentNullException"/> for a <c>null</c> reference.</summary>
        public static void NotNull<T>(T? value, string paramName) where T : class
        {
            if (value is null)
            {
                throw new ArgumentNullException(paramName);
            }
        }
    }
}
