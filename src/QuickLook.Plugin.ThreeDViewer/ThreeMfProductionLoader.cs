using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Assimp;

namespace QuickLook.Plugin.ThreeDViewer
{
    /// <summary>Loads the build graph of a 3MF package that uses the Production Extension.</summary>
    internal sealed class ThreeMfProductionLoader
    {
        private const string ModelRelationship = "http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel";
        private static readonly XNamespace Core = "http://schemas.microsoft.com/3dmanufacturing/core/2015/02";
        private static readonly XNamespace Production = "http://schemas.microsoft.com/3dmanufacturing/production/2015/06";
        private static readonly XNamespace Relationships = "http://schemas.openxmlformats.org/package/2006/relationships";
        private static readonly char[] Whitespace = { ' ', '\t', '\r', '\n' };

        private readonly Dictionary<string, ZipArchiveEntry> _entries;
        private readonly Dictionary<ZipArchiveEntry, ModelPart> _parts = new Dictionary<ZipArchiveEntry, ModelPart>();
        private readonly Dictionary<XElement, int> _meshIndices = new Dictionary<XElement, int>();
        private readonly HashSet<XElement> _ancestors = new HashSet<XElement>();
        private readonly Scene _scene = new Scene { RootNode = new Node("3MF") };
        private int _remainingInstances = 100000;
        private long _faceCount;

        private sealed class ModelPart
        {
            internal readonly Dictionary<int, XElement> Objects;
            internal readonly float Millimeters;

            internal ModelPart(XElement model)
            {
                Objects = model.Element(Core + "resources")?.Elements(Core + "object")
                    .ToDictionary(element => (int)element.Attribute("id")) ?? new Dictionary<int, XElement>();
                switch ((string)model.Attribute("unit"))
                {
                    case "micron": Millimeters = 0.001f; break;
                    case "centimeter": Millimeters = 10; break;
                    case "inch": Millimeters = 25.4f; break;
                    case "foot": Millimeters = 304.8f; break;
                    case "meter": Millimeters = 1000; break;
                    default: Millimeters = 1; break;
                }
            }
        }

        private ThreeMfProductionLoader(ZipArchive archive)
        {
            _entries = archive.Entries.ToDictionary(entry => entry.FullName, StringComparer.OrdinalIgnoreCase);
        }

        // Ordinary 3MF keeps Assimp's existing material and texture import.
        internal static Scene TryLoad(string path, out long faceCount)
        {
            faceCount = 0;
            using (var stream = File.OpenRead(path))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                var loader = new ThreeMfProductionLoader(archive);
                string rootPath = "3D/3dmodel.model";
                if (loader._entries.TryGetValue("_rels/.rels", out var relations))
                {
                    var modelLink = ReadXml(relations).Elements(Relationships + "Relationship")
                        .FirstOrDefault(link => (string)link.Attribute("Type") == ModelRelationship &&
                            (string)link.Attribute("TargetMode") != "External");
                    rootPath = (string)modelLink?.Attribute("Target") ?? rootPath;
                }

                if (!loader.TryGetPartEntry(rootPath, out var rootEntry))
                    return null;

                using (var modelStream = rootEntry.Open())
                using (var reader = CreateReader(modelStream))
                {
                    reader.MoveToContent();
                    if (reader.NamespaceURI != Core.NamespaceName || reader.LocalName != "model" ||
                        !DeclaresProduction(reader))
                        return null;

                    var model = XElement.Load(reader);
                    if (!model.Descendants().Attributes(Production + "path").Any())
                        return null;

                    loader.LoadBuild(model, rootEntry);
                    faceCount = loader._faceCount;
                    return loader._scene;
                }
            }
        }

        private void LoadBuild(XElement model, ZipArchiveEntry rootEntry)
        {
            var root = new ModelPart(model);
            _parts.Add(rootEntry, root);
            var oriented = new Node("Build", _scene.RootNode)
            {
                // 3MF uses Z-up. The viewport and other imported formats use Y-up.
                Transform = new Matrix4x4(1, 0, 0, 0, 0, 0, 1, 0, 0, -1, 0, 0, 0, 0, 0, 1)
            };
            _scene.RootNode.Children.Add(oriented);
            var build = RequiredElement(model, "build");
            foreach (var item in build.Elements(Core + "item"))
                AddInstance(oriented, root, item, root);
        }

        private void AddInstance(Node parent, ModelPart current, XElement reference, ModelPart root)
        {
            if (_remainingInstances-- <= 0 || _ancestors.Count >= 128)
                throw new InvalidDataException(LocalizedText.Get("TooManyComponents"));
            string path = (string)reference.Attribute(Production + "path");
            ModelPart part = current;
            if (path != null)
            {
                if (current != root || !TryGetPartEntry(path, out var entry))
                    throw new InvalidDataException(LocalizedText.Format("InvalidPartReference", path));
                if (!_parts.TryGetValue(entry, out part))
                {
                    var model = ReadXml(entry);
                    if (model.Name != Core + "model")
                        throw new InvalidDataException(LocalizedText.Format("InvalidPart", entry.FullName));
                    part = new ModelPart(model);
                    _parts.Add(entry, part);
                }
            }

            int id = (int)reference.Attribute("objectid");
            if (!part.Objects.TryGetValue(id, out var obj) || !_ancestors.Add(obj))
                throw new InvalidDataException(LocalizedText.Format("MissingOrCircularObject", id));

            var node = new Node((string)obj.Attribute("name") ?? id.ToString(), parent)
            {
                Transform = ReadTransform(reference, current.Millimeters),
            };
            if (obj.Element(Core + "mesh") is XElement geometry)
            {
                if (!_meshIndices.TryGetValue(obj, out int index))
                {
                    index = _scene.Meshes.Count;
                    _scene.Meshes.Add(ReadMesh(geometry, part.Millimeters));
                    _meshIndices.Add(obj, index);
                }
                _faceCount += _scene.Meshes[index].FaceCount;
                node.MeshIndices.Add(index);
            }
            else
            {
                foreach (var component in RequiredElement(obj, "components").Elements(Core + "component"))
                    AddInstance(node, part, component, root);
            }
            parent.Children.Add(node);
            _ancestors.Remove(obj);
        }

        private static Mesh ReadMesh(XElement geometry, float millimeters)
        {
            var mesh = new Mesh(PrimitiveType.Triangle);
            foreach (var vertex in RequiredElement(geometry, "vertices").Elements(Core + "vertex"))
            {
                mesh.Vertices.Add(new Vector3D(
                    Finite((float)vertex.Attribute("x") * millimeters),
                    Finite((float)vertex.Attribute("y") * millimeters),
                    Finite((float)vertex.Attribute("z") * millimeters)));
            }
            foreach (var triangle in RequiredElement(geometry, "triangles").Elements(Core + "triangle"))
            {
                int[] indices = { (int)triangle.Attribute("v1"), (int)triangle.Attribute("v2"), (int)triangle.Attribute("v3") };
                if (indices.Any(index => index < 0 || index >= mesh.VertexCount))
                    throw new InvalidDataException(LocalizedText.Get("MissingVertex"));
                mesh.Faces.Add(new Face(indices));
            }
            return mesh;
        }

        private static Matrix4x4 ReadTransform(XElement reference, float millimeters)
        {
            string text = (string)reference.Attribute("transform");
            if (text == null) return Matrix4x4.Identity;
            string[] fields = text.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 12)
                throw new InvalidDataException(LocalizedText.Get("InvalidTransform"));
            float[] v = Array.ConvertAll(fields, field => Finite(XmlConvert.ToSingle(field)));
            // The file stores rows for row vectors. Assimp uses column vectors.
            return new Matrix4x4(
                v[0], v[3], v[6], Finite(v[9] * millimeters),
                v[1], v[4], v[7], Finite(v[10] * millimeters),
                v[2], v[5], v[8], Finite(v[11] * millimeters),
                0, 0, 0, 1);
        }

        private bool TryGetPartEntry(string path, out ZipArchiveEntry entry)
        {
            string name = path.TrimStart('/');
            return _entries.TryGetValue(name, out entry) ||
                _entries.TryGetValue(Uri.UnescapeDataString(name), out entry);
        }

        private static bool DeclaresProduction(XmlReader reader)
        {
            while (reader.MoveToNextAttribute())
            {
                if (reader.NamespaceURI == XNamespace.Xmlns.NamespaceName && reader.Value == Production.NamespaceName)
                {
                    reader.MoveToElement();
                    return true;
                }
            }
            reader.MoveToElement();
            return false;
        }

        private static XElement RequiredElement(XElement parent, string name)
        {
            return parent.Element(Core + name) ?? throw new InvalidDataException(LocalizedText.Format("MissingElement", name));
        }

        private static float Finite(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new InvalidDataException(LocalizedText.Get("InvalidNumber"));
            return value;
        }

        private static XElement ReadXml(ZipArchiveEntry entry)
        {
            using (var stream = entry.Open())
            using (var reader = CreateReader(stream))
                return XElement.Load(reader);
        }

        private static XmlReader CreateReader(Stream stream)
        {
            return XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 128 * 1024 * 1024,
            });
        }
    }
}
