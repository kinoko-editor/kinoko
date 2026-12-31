namespace Kinoko.Core.Tests;

internal sealed class TemporaryFolder : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("kinoko-test-");
    public string this[string name] => Path.Combine(_folder.FullName, name);
    public string[] Files => Directory.GetFiles(_folder.FullName).Select(f => Path.GetFileName(f)).Order().ToArray();

    public string Write(string name, byte[] bytes)
    {
        File.WriteAllBytes(this[name], bytes);
        return this[name];
    }

    public void Dispose()
    {
        foreach (var file in _folder.GetFiles()) file.IsReadOnly = false;
        _folder.Delete(true);
    }
}
