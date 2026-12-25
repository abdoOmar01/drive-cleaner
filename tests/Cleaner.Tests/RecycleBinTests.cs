using Cleaner.Core.Safety;

namespace Cleaner.Tests;

public sealed class RecycleBinTests : IDisposable
{
    private readonly TempFolder _temp = new();
    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Recycled_folder_can_be_restored()
    {
        string marker = Guid.NewGuid().ToString();
        string folder = _temp.Dir("cleaner-test-item");
        File.WriteAllText(Path.Combine(folder, "marker.txt"), marker);

        Assert.True(await RecycleBin.SendAsync(folder, new PathGuard([]), IntPtr.Zero));
        Assert.False(Directory.Exists(folder));

        // The bin keeps the contents as $R<id> and the original location as $I<id>.
        string sid = System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
        string bin = Path.Combine(Path.GetPathRoot(folder)!, "$Recycle.Bin", sid);
        string info = Directory.GetFiles(bin, "$I*").Single(f => ReadShared(f).Contains(folder, StringComparison.OrdinalIgnoreCase));
        string stored = Path.Combine(bin, "$R" + Path.GetFileName(info)[2..]);
        Directory.Move(stored, folder);
        File.Delete(info);
        Assert.Equal(marker, File.ReadAllText(Path.Combine(folder, "marker.txt")));
    }

    [Fact]
    public async Task Refuses_protected_items_even_through_a_link()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RecycleBin.SendAsync(Environment.GetFolderPath(Environment.SpecialFolder.Windows), new PathGuard([]), IntPtr.Zero));

        // Stands in for a protected folder: the guard sees it as an installed program.
        string real = Path.GetDirectoryName(_temp.File(@"app\data\x.txt"))!;
        string link = Path.Combine(_temp.Path, "link");
        TempFolder.Junction(link, Path.Combine(_temp.Path, "app"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RecycleBin.SendAsync(Path.Combine(link, "data"), new PathGuard([real]), IntPtr.Zero));
        Assert.True(File.Exists(Path.Combine(real, "x.txt")));
    }

    private static string ReadShared(string path)
    {
        try { return System.Text.Encoding.Unicode.GetString(File.ReadAllBytes(path)); }
        catch (IOException) { return ""; }
    }
}
