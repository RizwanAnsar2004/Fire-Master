namespace Firebase.Management.Internal
{
    /// <summary>
    /// Firebase app ids are formatted <c>"1:{projectNumber}:{platform}:{hash}"</c>
    /// — the project number is embedded in the id itself. Confirmed against two
    /// independent sources during Milestone 0 research (<c>firebase-tools</c>
    /// and the official <c>fastlane-plugin-firebase_app_distribution</c>, which
    /// both derive App Distribution's <c>projects/{projectNumber}/apps/{appId}</c>
    /// resource name this way). Used so <c>AppsClient</c> can populate
    /// <see cref="Models.AndroidApp.ProjectNumber"/> / <see cref="Models.IosApp.ProjectNumber"/>
    /// without an extra round trip to fetch the parent project.
    /// </summary>
    internal static class AppIdParsing
    {
        public static string ExtractProjectNumber(string appId)
        {
            var parts = appId.Split(':');
            return parts.Length > 1 ? parts[1] : "";
        }
    }
}
