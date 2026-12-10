using System.IO;
using System.IO.Compression;

internal static class ProductionFixture
{
    internal static string CopyWithoutCube(string source, string directory)
    {
        string path = Path.Combine(directory, "Missing part.3mf");
        using (var input = File.OpenRead(source))
        using (var sourceArchive = new ZipArchive(input, ZipArchiveMode.Read))
        using (var output = File.Create(path))
        using (var targetArchive = new ZipArchive(output, ZipArchiveMode.Create))
        {
            foreach (var entry in sourceArchive.Entries)
            {
                if (entry.FullName == "3D/Objects/cube.model") continue;
                using (var from = entry.Open())
                using (var to = targetArchive.CreateEntry(entry.FullName).Open())
                    from.CopyTo(to);
            }
        }
        return path;
    }
}
