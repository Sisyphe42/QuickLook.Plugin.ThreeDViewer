# QuickLook.Plugin.ThreeDViewer

<a href="https://github.com/QL-Win/QuickLook"><img src="https://img.shields.io/badge/QuickLook-4.x-blue" alt="QuickLook 4.x"></a>
<a href="https://github.com/Sisyphe42/QuickLook.Plugin.ThreeDViewer/releases/latest"><img src="https://img.shields.io/github/v/release/Sisyphe42/QuickLook.Plugin.ThreeDViewer" alt="Release"></a>
<img src="https://img.shields.io/badge/.NET%20Framework-4.6.2-purple" alt=".NET 4.6.2">

A [QuickLook](https://github.com/QL-Win/QuickLook) plugin that previews 3D models
with spacebar — mouse rotate, glTF PBR materials, animation playback, and a
background that follows your dark/light theme.

**Formats:** `.glb` `.gltf` `.fbx` `.obj` `.stl` `.ply` `.3ds` `.dae` `.off` `.x3d` `.3mf`

## Install

1. Grab `QuickLook.Plugin.ThreeDViewer.qlplugin` from the
   [latest release](https://github.com/Sisyphe42/QuickLook.Plugin.ThreeDViewer/releases/latest).
2. Open it — QuickLook installs it and asks for a restart.
3. Select any 3D file and press <kbd>Space</kbd>.

> Note: another 3D plugin (e.g. the legacy
> [HelixViewer](https://github.com/jeremyhart/QuickLook.Plugin.HelixViewer))
> may conflict with this one; if `.obj` / `.stl` / `.ply` / `.3ds` previews
> don't open here, move that plugin's folder out of
> `UserData\QuickLook.Plugin\`.

Bambu Studio projects are supported when the 3MF build references mesh parts
inside the archive. The preview shows the assembled geometry. Bambu filament
assignments and painted regions are outside the geometry preview.

## Format settings

QuickLook reads `QuickLook.Plugin.ThreeDViewer.config` from its user data folder
(`UserData` beside the executable for a portable installation). Create or edit
the file as shown below. Set a format to `false` and restart QuickLook to let
another eligible plugin handle that format. Missing or invalid values default
to `true`.

```xml
<Settings>
  <EnableGlb>true</EnableGlb>
  <EnableGltf>true</EnableGltf>
  <EnableFbx>true</EnableFbx>
  <EnableObj>true</EnableObj>
  <EnableStl>true</EnableStl>
  <EnablePly>true</EnablePly>
  <Enable3ds>true</Enable3ds>
  <EnableDae>true</EnableDae>
  <EnableOff>true</EnableOff>
  <EnableX3d>true</EnableX3d>
  <Enable3mf>true</Enable3mf>
</Settings>
```

## Features

- **Mouse control** — left-drag rotate, right-drag pan, middle-drag pan, wheel
  zoom, with inertia.
- **Projection** — previews start in orthographic mode. Click the viewport
  and press <kbd>↑</kbd> to enter perspective and widen the field of view,
  or <kbd>↓</kbd> to narrow it and return to orthographic mode.
- **glTF PBR** — base color / metallic / roughness / emissive factors and
  embedded or external textures are read from the file and mapped onto WPF's
  material pipeline.
- **Animation** — the first playable clip loops automatically. Use the
  playback buttons or click the viewport and press <kbd>K</kbd> to pause
  or resume. For models with multiple clips, <kbd>J</kbd> and <kbd>L</kbd>
  cycle backward and forward. Each new clip starts at its first frame and
  stays paused if you paused playback.
- **Theme aware** — background, status text and ViewCube follow the system
  dark/light theme; the host title bar is synced via `ContextObject.Theme`.
- **Large models** — above 500k faces the mesh is uniformly downsampled to
  ≤120k triangles with a notice banner; the UI never blocks.
- **Fast first frame** — one-time warmup at QuickLook startup moves all JIT /
  template initialization off the preview path; `View()` returns in ~1 ms and
  the model streams in on a background thread.

The preview follows the Windows UI language. Simplified Chinese and English
are available, with English as the fallback.

## Preview quality note

WPF's Viewport3D is a fixed-function pipeline, so PBR rendering is an
approximation (factors drive diffuse/specular/emissive), not physically based
IBL. Normal/occlusion maps, morph targets and animation blending are not
rendered.

## Build

Requires .NET SDK (any recent version) — the project targets .NET Framework
4.6.2 via reference assemblies.

```powershell
dotnet build src\QuickLook.Plugin.ThreeDViewer -c Release
powershell -File scripts\build.ps1            # build + create .qlplugin
```

`scripts\build.ps1` also supports `-Deploy` (copy to QuickLook's UserData),
`-DisableHelixViewer` / `-RollbackHelixViewer` (take over the legacy plugin's
extensions). Nothing is applied without those flags.

For a fresh Windows checkout, run `pwsh -File scripts/restore-build-deps.ps1`
first. It downloads and verifies the pinned QuickLook host contract and
third-party DLLs into `artefacts/deps`.

## Release

Update `QuickLook.Plugin.Metadata.config` and the assembly/file versions in
`AssemblyInfo.cs`, then push the release commit and workflow to `main`.
Push the matching `vX.Y.Z` tag separately. GitHub Actions checks the versions,
builds the tagged checkout, runs the WPF regression suite, and attaches the
`.qlplugin` package to a GitHub Release draft. Publish the draft after manual
verification.

For a build without a release, run **Build plugin and draft release** manually.
The default manual run builds and tests the selected ref and provides a
downloadable artifact. Select **Create a GitHub draft release after
validation** and supply an existing tag to retry creating a draft manually.

## Test

From a Windows checkout with PowerShell 7 and the .NET SDK, run the complete
suite with one command.

```powershell
pwsh -File scripts/test.ps1
```

The **Windows regression** workflow runs this same command on branch
pushes, pull requests, and manual runs. Tag pushes use the release
workflow described above.

The script restores missing dependencies, builds a Release package in a
temporary directory, checks its contents, and runs the unpacked plugin in
both x64 and x86 WPF hosts. QuickLook can stay open. The development link,
installed plugins, and existing package are left alone. Use
`-Architecture x64` or `-Architecture x86` to run just one host.

The tests render a required sample for each of the 11 formats, load the
other [model fixtures](test/models/README.md), and check the simplification
threshold with generated grids. They also check Unicode PLY paths, linked
and invalid 3MF parts, animation timing and clip switching, camera controls,
localization, and format switches in isolated settings. The FBX checks
cover external textures, Unicode, punctuation, relative and long paths,
symbolic links, and a local UNC share. The runner reports any path cases
skipped because of Windows settings or permissions.

To preview extra models with the regression host, build the plugin normally
and run `dotnet run --project test/Regression -c Release -- <model paths>`.

## License

[MIT](LICENSE)
