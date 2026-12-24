using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OscFlightTelemetry.EditorTools
{
    /// <summary>
    /// 機体 (PlaneBody) の後ろに、直近 5 秒の軌跡を線で表示する (TrailRenderer)。
    /// 機体の位置は同期されるので、スクリプトなしで全員に見える。
    /// 秒数・太さ・色は、作成後に FlightTrail の Trail Renderer で変えられる (再実行しても変えた値は維持する)。
    /// </summary>
    public static class OscFlightTrailSetup
    {
        const string MenuPath = "Tools/OSC Flight/Setup Flight Trail In Open Scene";
        const string TrailName = "FlightTrail";
        const string MaterialPath = "Assets/Materials/FlightTrail.mat";

        const float TrailSeconds = 5f;
        const float TrailWidth = 0.06f;          // m
        const float MinVertexDistance = 0.05f;   // m。静止中の細かい揺れで点を増やさない
        static readonly Color TrailColor = new Color(0f, 0.6f, 1f);

        [MenuItem(MenuPath)]
        public static void Setup()
        {
            var scene = SceneManager.GetActiveScene();
            var plane = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "PlaneBody");
            if (plane == null)
            {
                Debug.LogError("[OscFlight] 'PlaneBody' がシーンに見つかりません。");
                return;
            }
            var existing = plane.transform.Find(TrailName);
            if (existing != null)
            {
                Selection.activeGameObject = existing.gameObject;
                Debug.Log("[OscFlight] 軌跡は設定済みです。秒数は Trail Renderer の Time で変えられます。");
                return;
            }

            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
            {
                // 光の影響を受けず、頂点カラーの透明度が効くシェーダー
                material = new Material(Shader.Find("Sprites/Default"));
                AssetDatabase.CreateAsset(material, MaterialPath);
            }

            var go = new GameObject(TrailName);
            go.transform.SetParent(plane.transform, false);
            var trail = go.AddComponent<TrailRenderer>();
            trail.sharedMaterial = material;
            trail.time = TrailSeconds;
            trail.widthMultiplier = TrailWidth;
            trail.minVertexDistance = MinVertexDistance;
            trail.shadowCastingMode = ShadowCastingMode.Off;
            trail.receiveShadows = false;
            // 機体側は濃く、古い側ほど薄くする
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(TrailColor, 0f), new GradientColorKey(TrailColor, 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.7f, 0.6f), new GradientAlphaKey(0f, 1f) });
            trail.colorGradient = gradient;

            Undo.RegisterCreatedObjectUndo(go, "Setup Flight Trail");
            Selection.activeGameObject = go;
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[OscFlight] 5 秒の軌跡を設定しました。シーンを保存してください。");
        }
    }
}
