# Test models

Run `pwsh -File scripts/test.ps1` from the repository root. The regression
suite creates temporary PLY grids with 500,000 and 500,001 triangles. It
checks the rendered triangle count and the simplification notice at both
sizes. The larger performance fixtures below are optional and Git ignores
them.

## Generate large fixtures

```bash
# ASCII PLY grids with approximately 603,000 and 335,000 triangles.
python - <<'PY'
def ply_grid(path, N):
    with open(path,'w') as f:
        f.write("ply\nformat ascii 1.0\nelement vertex %d\nproperty float x\nproperty float y\nproperty float z\nelement face %d\nproperty list uchar int vertex_indices\nend_header\n"%(N*N,(N-1)*(N-1)*2))
        for j in range(N):
            for i in range(N): f.write("%.4f %.4f %.4f\n"%(i*0.01,j*0.01,0.0))
        for j in range(N-1):
            for i in range(N-1):
                a=j*N+i;b=a+1;c=a+N;d=c+1
                f.write("3 %d %d %d\n"%(a,b,d)); f.write("3 %d %d %d\n"%(a,d,c))
ply_grid("big.ply", 410)   # 334,562 faces
ply_grid("huge.ply", 550)  # 602,802 faces
PY

# Binary STL grid with approximately 625,000 triangles.
python - <<'PY'
import struct
n=560
tris=[]
for j in range(n-1):
    for i in range(n-1):
        a=(i*0.01,j*0.01,0.0); b=((i+1)*0.01,j*0.01,0.0); c=((i+1)*0.01,(j+1)*0.01,0.0); d=(i*0.01,(j+1)*0.01,0.0)
        tris.append((a,b,c)); tris.append((a,c,d))
with open("heavy.stl","wb") as f:
    f.write(b"\0"*80); f.write(struct.pack("<I",len(tris)))
    for t in tris:
        f.write(struct.pack("<3f",0,0,1))
        for v in t: f.write(struct.pack("<3f",*v))
        f.write(struct.pack("<H",0))
PY
```

## Fixture coverage

| Fixture | Expected result |
|---|---|
| `sample.*` (11 formats) | Each supported format opens through its import path. |
| [Production assembly](production-assembly.3mf) | The synthetic Bambu-style 3MF shows one tetrahedron and two separate cubes for a total of 28 faces. It covers cross-part references, shared object IDs across parts, instance translations, and repeated instances. |
| [Unicode FBX path](fbx-unicode-path/%E6%96%B9%E5%9D%97%E2%80%93%E7%90%83.FBX) | A byte-identical copy of `sample.fbx` with a Chinese filename, an en dash, and an uppercase extension. The preview shows 732 faces, plays the animation, and loads the adjacent checkerboard texture. |
| `rich.glb` | PBR factors, four texture slots, and embedded textures. Suzanne moves vertically in the first clip. Switch to the second clip to see Suzanne return to rest and the torus rotate. |
| `bones.glb` | Skinning and skeletal animation with 12 bones. |
| `multi-anim.glb`, `hierarchy.glb` | Animation channels and nested node transforms. |
| `glass-glow.glb` | Alpha blending and emissive materials. |
| `gltf-with-textures/`, `obj-with-mtl/` | External textures and material files load from the model directory. |
| `knot.stl`, `bumpy.stl`, `twomat.obj`, `scene.3ds` | Smooth normals and models with multiple materials. |
| `big.ply` (334,562 faces, generated locally) | The full mesh remains visible. |
| `huge.ply`, `heavy.stl` (over 500,000 faces, generated locally) | The preview samples the mesh and displays a notice. |

## Check format switches manually

1. With the default settings, preview `production-assembly.3mf` and confirm
   that ThreeDViewer reports 28 faces.
2. Set `Enable3mf` to `false` in `QuickLook.Plugin.ThreeDViewer.config` in
   QuickLook's user data directory, then restart QuickLook. Preview
   `sample.3mf` to check whether another eligible plugin handles it. Open the
   Unicode FBX fixture and confirm that ThreeDViewer still previews it.
3. Set `Enable3mf` back to `true` and restart QuickLook. Confirm that
   ThreeDViewer previews the assembly again.
