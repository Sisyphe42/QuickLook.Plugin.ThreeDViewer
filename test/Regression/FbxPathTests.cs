using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

internal static class FbxPathTests
{
    private const string FixtureName = "model.fbx";
    private const string TextureName = "checker.png";

    private static readonly string[] ShortPaths =
    {
        @"ascii\model.fbx",
        @"Directory With Spaces\Model With Spaces.fbx",
        @"folder (v1) [sets] {draft}\model.fbx",
        @"punctuation\model (v1) [set] {draft}.fbx",
        @"symbols # & + % @ ! $ ' ,\model # & + % @ ! $ ' ,.fbx",
        @"literal%20space%23\model%25.fbx",
        @"3D PEOPLE – Mega Collection for Cinema 4D\fbx\sample.fbx",
        @"模型 文件夹\sample.fbx",
        @"Chinese filename\方块与球.FBX",
        @"日本語 한글 Русский\模型.fbx",
        "café\\Cafe\u0301.fbx",
        @"Emoji 🧊\Model 🧊.fbx",
        @"dots\ model.v2.preview.fbx",
    };

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateSymbolicLinkW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CreateSymbolicLink(string name, string target, int flags);

    internal static void Run(string models, string scratch, Action<string> preview)
    {
        string cases = Path.Combine(scratch, "fbx-paths");
        foreach (string relative in ShortPaths)
        {
            string path = Path.Combine(cases, relative);
            CopyFixture(models, path);
            preview(path);
        }
        int count = ShortPaths.Length;
        string ascii = Path.Combine(cases, "ascii", FixtureName);

        string previousDirectory = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = cases;
            preview(@".\ascii\..\ascii\model.fbx");
            preview(ascii.Replace('\\', '/'));
            count += 2;
        }
        finally
        {
            Environment.CurrentDirectory = previousDirectory;
        }

        bool longPathsEnabled = Equals(Registry.GetValue(
            @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 0), 1);
        foreach (int length in new[] { 240, 259, 260, 270, 320 })
        {
            string folder = Path.Combine(cases, "deep-" + length, "level-one", "level-two");
            string path = Path.Combine(folder, new string('a', length - folder.Length - FixtureName.Length - 2), FixtureName);
            CopyFixture(models, ExtendedPath(path));
            if (longPathsEnabled || length == 240)
            {
                preview(path);
                count++;
            }
            if (length == 320)
            {
                preview(ExtendedPath(path));
                count++;
            }
        }
        if (!longPathsEnabled)
            Console.WriteLine("Skipped unprefixed FBX paths of 259+ characters because Windows long paths are disabled.");

        string alias = Path.Combine(cases, "development alias – 模型");
        const int DirectoryLink = 1;
        const int AllowUnprivilegedCreate = 2;
        if (CreateSymbolicLink(alias, Path.GetDirectoryName(ascii), DirectoryLink | AllowUnprivilegedCreate))
        {
            try
            {
                preview(Path.Combine(alias, FixtureName));
                count++;
            }
            finally
            {
                Directory.Delete(alias);
            }
        }
        else
            Console.WriteLine("Skipped symbolic-link FBX preview: Win32 error " + Marshal.GetLastWin32Error());

        string drive = Path.GetPathRoot(ascii);
        if (drive.Length == 3 && drive[1] == ':')
        {
            string unc = @"\\localhost\" + drive[0] + @"$\" + ascii.Substring(drive.Length);
            if (File.Exists(unc))
            {
                preview(unc);
                count++;
            }
            else
                Console.WriteLine("Skipped UNC FBX preview: the local drive share is unavailable.");
        }
        Console.WriteLine("PASS: " + count + " FBX path cases with animation and external texture.");
    }

    internal static string ExtendedPath(string path)
    {
        return path.StartsWith(@"\\", StringComparison.Ordinal)
            ? @"\\?\UNC\" + path.Substring(2)
            : @"\\?\" + path;
    }

    private static void CopyFixture(string models, string path)
    {
        string folder = Path.GetDirectoryName(path);
        Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(models, "sample.fbx"), path);
        File.Copy(Path.Combine(models, TextureName), Path.Combine(folder, TextureName));
    }
}
