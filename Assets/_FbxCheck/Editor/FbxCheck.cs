using System.IO;
using UnityEditor;
using UnityEngine;

public static class FbxCheck
{
    static readonly string[] Files =
    {
        @"D:\Dev\UE\drpg01 5.8\SourceArt\MassageGame\fbx\SM_aroma_candle.fbx",
        @"D:\Dev\UE\drpg01 5.8\SourceArt\MassageGame\fbx\SM_massage_table.fbx",
        @"D:\Dev\UE\drpg01 5.8\SourceArt\MassageGame\fbx\SM_spa_plant.fbx",
        @"D:\Dev\Unity\diver-in-deepsea\Assets\Deepsea\Models\HumpbackWhale\HumpbackWhale.fbx",
        @"D:\Dev\Unity\fuzoku-sim\Assets\_Project\Art\Models\DetailedTarget_Blender.fbx",
        @"D:\Dev\Apps\CodexTest\rig-work.local\drowned.fbx",
    };

    public static void Run()
    {
        var dir = "Assets/_FbxCheck/Import";
        Directory.CreateDirectory(dir);
        for (var i = 0; i < Files.Length; i++) File.Copy(Files[i], $"{dir}/f{i}.fbx", true);
        AssetDatabase.Refresh();
        for (var i = 0; i < Files.Length; i++)
        {
            var line = Path.GetFileName(Files[i]) + ": ";
            try
            {
                var r = PosingStudio.FbxLoader.Load(Files[i]);
                line += $"mine v={r.Mesh.vertexCount} sub={r.Mesh.subMeshCount} tex={r.Textures.Count} b={r.Mesh.bounds.center:F3}/{r.Mesh.bounds.size:F3}";
            }
            catch (System.Exception e) { line += "mine ERROR " + e.Message; }
            var go = AssetDatabase.LoadAssetAtPath<GameObject>($"{dir}/f{i}.fbx");
            if (go != null)
            {
                var inst = Object.Instantiate(go);
                Bounds? b = null;
                int v = 0;
                foreach (var rr in inst.GetComponentsInChildren<Renderer>())
                {
                    Mesh m = rr is SkinnedMeshRenderer s ? s.sharedMesh : rr.GetComponent<MeshFilter>()?.sharedMesh;
                    if (m != null) v += m.vertexCount;
                    if (b == null) b = rr.bounds; else { var bb = b.Value; bb.Encapsulate(rr.bounds); b = bb; }
                }
                line += $" | unity v={v} b={b?.center:F3}/{b?.size:F3}";
                Object.DestroyImmediate(inst);
            }
            Debug.Log("[FbxCheck] " + line);
        }
    }
}
