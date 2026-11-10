# Test models

This directory contains the model fixtures for ThreeDViewer. Generate
`big.ply`, `huge.ply`, and `heavy.stl` locally for performance tests. Git
ignores these three files.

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
| `rich.glb` | PBR factors, four texture slots, two animation clips, and embedded textures. |
| `bones.glb` | Skinning and skeletal animation with 12 bones. |
| `multi-anim.glb`, `hierarchy.glb` | Animation channels and nested node transforms. |
| `glass-glow.glb` | Alpha blending and emissive materials. |
| `gltf-with-textures/`, `obj-with-mtl/` | External textures and material files load from the model directory. |
| `knot.stl`, `bumpy.stl`, `twomat.obj`, `scene.3ds` | Smooth normals and models with multiple materials. |
| `big.ply` (334,562 faces, generated locally) | The full mesh remains visible. |
| `huge.ply`, `heavy.stl` (over 500,000 faces, generated locally) | The preview samples the mesh and displays a notice. |
