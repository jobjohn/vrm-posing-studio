using System;
using UnityEngine;

namespace PosingStudio
{
    /// <summary>ビューポートに出す床の格子（1m ごと・25cm の細線・X と奥行きの軸）。オーバーレイのレイヤーなので撮影には写らない</summary>
    public sealed class GridGuide : MonoBehaviour
    {
        Transform quad;
        Func<float> floorHeight;

        public bool Visible
        {
            get => quad != null && quad.gameObject.activeSelf;
            set { if (quad != null) quad.gameObject.SetActive(value); }
        }

        public void Initialize(Func<float> floorHeight)
        {
            this.floorHeight = floorHeight;
            var material = new Material(Resources.Load<Shader>("Shaders/StudioGridGuide"));
            var mesh = new Mesh { name = "GridGuide" };
            mesh.SetVertices(new[] { new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f) });
            mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            mesh.RecalculateBounds();
            quad = OverlayUtil.CreateMeshObject("GridGuideQuad", transform, mesh, material).transform;
            quad.localScale = new Vector3(60f, 1f, 60f);
        }

        void LateUpdate()
        {
            if (quad == null || floorHeight == null) return;
            quad.position = new Vector3(0f, floorHeight(), 0f);
        }
    }
}
