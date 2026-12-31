using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using QuickLook.Common.Helpers;
using QuickLook.Common.Plugin;

internal static class RoutingTests
{
    private static readonly Dictionary<string, string> Settings = new Dictionary<string, string>
    {
        { ".glb", "EnableGlb" },
        { ".gltf", "EnableGltf" },
        { ".fbx", "EnableFbx" },
        { ".obj", "EnableObj" },
        { ".stl", "EnableStl" },
        { ".ply", "EnablePly" },
        { ".3ds", "Enable3ds" },
        { ".dae", "EnableDae" },
        { ".off", "EnableOff" },
        { ".x3d", "EnableX3d" },
        { ".3mf", "Enable3mf" },
    };

    internal static string[] GetSamples(string directory)
    {
        var files = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Where(path => Settings.ContainsKey(Path.GetExtension(path).ToLowerInvariant())).ToArray();
        var names = new HashSet<string>(files.Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
        foreach (string extension in Settings.Keys)
            if (!names.Contains("sample" + extension))
                throw new FileNotFoundException("Missing required preview fixture: sample" + extension);
        return files;
    }

    internal static void Run(string pluginPath, string scratch)
    {
        string host = Path.Combine(scratch, "configuration-host");
        string userData = Path.Combine(host, "UserData");
        Directory.CreateDirectory(userData);
        File.WriteAllText(Path.Combine(host, "portable.lock"), "");
        string executable = Assembly.GetExecutingAssembly().Location;
        foreach (string input in new[] { executable, typeof(IViewer).Assembly.Location, typeof(HelixToolkit.Wpf.HelixViewport3D).Assembly.Location })
            File.Copy(input, Path.Combine(host, Path.GetFileName(input)));
        string runner = Path.Combine(host, Path.GetFileName(executable));
        string config = Path.Combine(userData, "QuickLook.Plugin.ThreeDViewer.config");

        RunCase(runner, pluginPath, "");
        foreach (var entry in Settings)
        {
            File.WriteAllText(config, "<Settings>" + Setting(entry.Value, "false") + "</Settings>");
            RunCase(runner, pluginPath, entry.Key);
        }

        File.WriteAllText(config, "<Settings>" + string.Concat(Settings.Values.Select(key => Setting(key, "false"))) + "</Settings>");
        RunCase(runner, pluginPath, string.Join(",", Settings.Keys));

        File.WriteAllText(config, "<Settings><EnableFbx>invalid</EnableFbx><Enable3mf>true</Enable3mf></Settings>");
        RunCase(runner, pluginPath, "");
        Console.WriteLine("PASS: all 11 format switches, defaults, all disabled, and re-enable after restart.");
    }

    private static string Setting(string key, string value)
    {
        return "<" + key + ">" + value + "</" + key + ">";
    }

    private static void RunCase(string runner, string pluginPath, string disabled)
    {
        var setup = new AppDomainSetup { ApplicationBase = Path.GetDirectoryName(runner) };
        var domain = AppDomain.CreateDomain("Routing regression", null, setup);
        try
        {
            domain.ExecuteAssembly(runner, new[] { "--check-routing", pluginPath, disabled });
        }
        finally
        {
            AppDomain.Unload(domain);
        }
    }

    internal static void CheckCase(string pluginPath, string disabled)
    {
        string userData = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "UserData");
        if (SettingHelper.LocalDataPath.TrimEnd('\\') != userData.TrimEnd('\\'))
            throw new InvalidOperationException("The routing fixture must use its own portable UserData directory.");

        const string pluginType = "QuickLook.Plugin.ThreeDViewer.Plugin";
        var entry = Assembly.LoadFrom(pluginPath).GetType(pluginType, true);
        var disabledFormats = new HashSet<string>(disabled.Split(','));
        foreach (string extension in Settings.Keys)
        {
            // QuickLook may query a fresh plugin instance for every preview.
            var plugin = (IViewer)Activator.CreateInstance(entry);
            string path = "sample" + extension.ToUpperInvariant();
            if (plugin.CanHandle(path) == disabledFormats.Contains(extension))
                throw new InvalidOperationException("Incorrect preview routing for " + path + " with disabled formats: " + disabled);
        }

        var viewer = (IViewer)Activator.CreateInstance(entry);
        string folder = Path.Combine(userData, "sample.fbx");
        Directory.CreateDirectory(folder);
        if (viewer.CanHandle(folder) || viewer.CanHandle("sample.txt") || viewer.CanHandle(null))
            throw new InvalidOperationException("A folder, unsupported extension, or null path was claimed.");
    }
}
