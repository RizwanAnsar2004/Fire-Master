using System;
using System.IO;

namespace Firebase.Management.Tests.TestSupport
{
    /// <summary>Loads recorded JSON responses from <c>Fixtures/</c> (copied to the test output directory).</summary>
    public static class Fixtures
    {
        public static string Load(string fileName)
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName);
            return File.ReadAllText(path);
        }
    }
}
