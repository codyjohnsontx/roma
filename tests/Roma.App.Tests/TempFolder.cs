namespace Roma.App.Tests;

/// <summary>The folder of one test's database.</summary>
internal static class TempFolder
{
    /// <summary>
    /// Deletes the folder once nothing uses it. A sync that was cut off by closing the app can still be reading
    /// the database for a moment, and Windows does not delete a file that is open.
    /// </summary>
    public static void Delete(string folder)
    {
        for (var tries = 0; ; tries++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && tries < 100)
            {
                Thread.Sleep(50);
            }
        }
    }
}
