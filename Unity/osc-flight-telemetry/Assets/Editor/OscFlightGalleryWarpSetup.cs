using System.Linq;
using ClusterVR.CreatorKit.World.Implements.WarpPortal;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OscFlightTelemetry.EditorTools
{
    /// <summary>
    /// 体育館の窓側の廊下 (2 階) に上がるワープを左右に作る。
    /// 床の円に乗ると同じ側の廊下へ、廊下の円に乗ると 1 階へ移動する (乗った本人だけ)。
    /// モデルの階段はステージの裏にあり、手前の壁 (Back_Wall.001_1 / _2) で隠れているので使わない。
    /// 位置は体育館の現在の大きさ (Gym の scale 1.2758, 1.2758, 1.972897) に合わせた値。
    /// </summary>
    public static class OscFlightGalleryWarpSetup
    {
        const string MenuPath = "Tools/OSC Flight/Setup Gallery Warp In Open Scene";
        const string RootName = "GalleryWarp";
        const string MaterialPath = "Assets/Materials/GalleryWarp.mat";

        const float FloorY = -0.7f;
        const float GalleryY = 4.4f;
        const float PadSize = 1f;
        static readonly Color PadColor = new Color(0f, 0.6f, 1f);

        [MenuItem(MenuPath)]
        public static void Setup()
        {
            var scene = SceneManager.GetActiveScene();
            var roots = scene.GetRootGameObjects();
            if (roots.All(g => g.name != "Gym"))
            {
                Debug.LogError("[OscFlight] 'Gym' がシーンに見つかりません。");
                return;
            }
            var existing = roots.FirstOrDefault(g => g.name == RootName);
            if (existing != null)
            {
                Selection.activeGameObject = existing;
                Debug.Log("[OscFlight] 2 階へのワープは設定済みです。作り直すときは GalleryWarp を削除してから実行してください。");
                return;
            }

            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
            {
                material = new Material(Shader.Find("Unlit/Color")) { color = PadColor };
                AssetDatabase.CreateAsset(material, MaterialPath);
            }

            var root = new GameObject(RootName);
            SceneManager.MoveGameObjectToScene(root, scene);
            foreach (var side in new[] { -1f, 1f })
            {
                var name = side < 0f ? "Left" : "Right";
                // 到着地点は、反対向きのワープの円から離す (着いた直後に戻されないように)
                CreateWarp(root.transform, $"{name}_Up", "2F", material,
                    new Vector3(side * 15f, FloorY, 6f), new Vector3(side * 16.5f, GalleryY, 6f), side);
                CreateWarp(root.transform, $"{name}_Down", "1F", material,
                    new Vector3(side * 16.5f, GalleryY, 2f), new Vector3(side * 12.5f, FloorY, 6f), side);
            }
            Undo.RegisterCreatedObjectUndo(root, "Setup Gallery Warp");
            Selection.activeGameObject = root;
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[OscFlight] 2 階の廊下へのワープを設定しました。シーンを保存してください。");
        }

        static void CreateWarp(Transform root, string name, string label, Material material, Vector3 position, Vector3 arrival, float side)
        {
            var warp = new GameObject(name);
            warp.transform.SetParent(root, false);
            warp.transform.position = position;

            var target = new GameObject("Target");
            target.transform.SetParent(warp.transform, false);
            target.transform.position = arrival;
            target.transform.rotation = Quaternion.Euler(0f, side * -90f, 0f); // 体育館の内側を向く

            var trigger = warp.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = new Vector3(0f, 1f, 0f);
            trigger.size = new Vector3(PadSize * 0.7f, 2f, PadSize * 0.7f);
            var portal = new SerializedObject(warp.AddComponent<PlayerEnterWarpPortal>());
            portal.FindProperty("target").objectReferenceValue = target.transform;
            portal.ApplyModifiedPropertiesWithoutUndo();

            var pad = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pad.name = "Pad";
            Object.DestroyImmediate(pad.GetComponent<Collider>());
            pad.transform.SetParent(warp.transform, false);
            pad.transform.localPosition = new Vector3(0f, 0.01f, 0f);
            pad.transform.localScale = new Vector3(PadSize, 0.01f, PadSize);
            pad.GetComponent<Renderer>().sharedMaterial = material;

            var text = new GameObject("Label").AddComponent<TextMeshPro>();
            text.transform.SetParent(warp.transform, false);
            text.rectTransform.sizeDelta = new Vector2(1.5f, 0.6f);
            text.transform.localPosition = new Vector3(0f, 2.2f, 0f);
            text.transform.localRotation = Quaternion.Euler(0f, side * 90f, 0f); // 体育館の内側から読める向き
            text.text = label;
            text.fontSize = 5f;
            text.fontStyle = FontStyles.Bold;
            text.color = PadColor;
            text.alignment = TextAlignmentOptions.Center;
        }
    }
}
