using System.Collections;
using System.IO;
using UnityEngine;

namespace MonstrumRu
{
    internal static class FuelBarrelCaps
    {
        public static IEnumerator InstallWhenReady(string root)
        {
            var path = Path.Combine(root, "fuel-barrel-caps.bin");
            if (!File.Exists(path)) yield break;
            var generation = FinishGeneration.Instance;
            if (generation == null || generation.loadingScreen == null) yield break;
            while (generation != null && generation.loadingScreen.activeSelf) yield return null;
            if (generation == null) yield break;
            Install(path);
        }

        static void Install(string path)
        {
            var vertices = new Vector3[38];
            var normals = new Vector3[38];
            var tangents = new Vector4[38];
            var uv = new Vector2[38];
            var triangles = new int[108];
            if (new FileInfo(path).Length != vertices.Length * 12 * sizeof(float) + triangles.Length * sizeof(ushort))
                return;
            using (var reader = new BinaryReader(File.OpenRead(path)))
            {
                for (int i = 0; i < vertices.Length; i++)
                {
                    vertices[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    normals[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    tangents[i] = new Vector4(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    uv[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                }
                for (int i = 0; i < triangles.Length; i++)
                {
                    triangles[i] = reader.ReadUInt16();
                    if (triangles[i] >= vertices.Length) return;
                }
            }

            foreach (var filter in Resources.FindObjectsOfTypeAll<MeshFilter>())
            {
                if (!filter.gameObject.scene.IsValid() || !filter.gameObject.scene.isLoaded ||
                    filter.sharedMesh == null || filter.sharedMesh.name != "Fuel_Pump_Rig:Fuel_Main" ||
                    filter.transform.Find("MonstrumRu Barrel Caps") != null) continue;
                var renderer = filter.GetComponent<MeshRenderer>();
                if (renderer == null) continue;
                var materials = renderer.sharedMaterials;
                if (materials.Length <= 11 || materials[3] == null || materials[11] == null ||
                    materials[11].name != "MonstrumRU_FuelSigns") continue;

                var mesh = new Mesh { name = "MonstrumRu Barrel Caps", vertices = vertices, normals = normals,
                    tangents = tangents, uv = uv, triangles = triangles };
                mesh.RecalculateBounds();
                var caps = new GameObject(mesh.name);
                caps.transform.SetParent(filter.transform, false);
                caps.layer = filter.gameObject.layer;
                caps.AddComponent<MeshFilter>().sharedMesh = mesh;
                caps.AddComponent<MeshRenderer>().sharedMaterial = materials[3];
                Debug.Log("MonstrumRu installed visual barrel caps on " + filter.name);
            }
        }
    }
}
