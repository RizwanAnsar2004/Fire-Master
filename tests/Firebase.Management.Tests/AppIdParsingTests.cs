using Firebase.Management.Internal;
using Xunit;

namespace Firebase.Management.Tests
{
    // TC-EDGE-009: a small pure function with no prior dedicated test — exercised indirectly via
    // AppsClientTests, but its own edge cases (malformed input) were never isolated.
    public class AppIdParsingTests
    {
        [Theory]
        [InlineData("1:123456789012:android:abcdef123456", "123456789012")]
        [InlineData("1:123456789012:ios:abcdef123456", "123456789012")]
        public void ExtractProjectNumber_WellFormedAppId_ReturnsProjectNumber(string appId, string expected)
        {
            Assert.Equal(expected, AppIdParsing.ExtractProjectNumber(appId));
        }

        [Theory]
        [InlineData("malformed")]      // no colons at all
        [InlineData("")]               // empty string
        [InlineData("1:")]             // one colon, empty second segment
        public void ExtractProjectNumber_MalformedAppId_ReturnsEmptyStringRatherThanThrowing(string appId)
        {
            Assert.Equal("", AppIdParsing.ExtractProjectNumber(appId));
        }

        [Fact]
        public void ExtractProjectNumber_SingleColon_ReturnsSecondSegment()
        {
            // Only one colon present — still has a "second segment" (index 1), which the
            // function returns even though it isn't really a project number in this shape.
            Assert.Equal("x", AppIdParsing.ExtractProjectNumber("1:x"));
        }
    }
}
