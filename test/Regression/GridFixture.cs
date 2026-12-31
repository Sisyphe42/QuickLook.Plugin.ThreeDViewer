using System.IO;
using System.Text;

internal static class GridFixture
{
    // Two triangles per cell put a 500 x 500 grid exactly at the preview limit.
    internal static string Write(string directory, bool extraFace)
    {
        const int cells = 500;
        const int side = cells + 1;
        int count = cells * cells * 2 + (extraFace ? 1 : 0);
        string path = Path.Combine(directory, "grid-" + count + ".ply");
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            writer.Write(Encoding.ASCII.GetBytes(
                "ply\nformat binary_little_endian 1.0\nelement vertex " + side * side +
                "\nproperty float x\nproperty float y\nproperty float z\nelement face " + count +
                "\nproperty list uchar int vertex_indices\nend_header\n"));
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    writer.Write((float)x);
                    writer.Write((float)y);
                    writer.Write(0f);
                }
            for (int y = 0; y < cells; y++)
                for (int x = 0; x < cells; x++)
                {
                    int a = y * side + x;
                    Triangle(writer, a, a + 1, a + side + 1);
                    Triangle(writer, a, a + side + 1, a + side);
                }
            if (extraFace) Triangle(writer, 0, 1, side);
        }
        return path;
    }

    private static void Triangle(BinaryWriter writer, int a, int b, int c)
    {
        writer.Write((byte)3);
        writer.Write(a);
        writer.Write(b);
        writer.Write(c);
    }
}
