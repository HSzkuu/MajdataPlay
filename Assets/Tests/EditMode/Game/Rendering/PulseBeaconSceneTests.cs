using System.Linq;
using MajdataPlay.Scenes.List;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

#nullable enable
namespace MajdataPlay.Tests.Game.Rendering
{
    /// <summary>Checks that the replacement display resolves to the same sprite in each scene.</summary>
    public sealed class PulseBeaconSceneTests
    {
        /// <summary>Opens the real scene so missing prefab and sprite links fail the test.</summary>
        /// <param name="sceneName">The name of the scene containing a Pulse Beacon.</param>
        [TestCase("Calibrator")]
        [TestCase("List")]
        [TestCase("Practice")]
        [TestCase("Result")]
        [TestCase("TotalResult")]
        public void Scene_UsesPulseBeaconSprite(string sceneName)
        {
            var scene = EditorSceneManager.OpenPreviewScene($"Assets/Scenes/{sceneName}.unity");
            try
            {
                var beacon = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<XxlbAnimation>(true))
                    .Single();
                var renderer = beacon.GetComponent<SpriteRenderer>();
                Assert.That(beacon.name, Is.EqualTo("Pulse Beacon"));
                Assert.That(renderer, Is.Not.Null);
                Assert.That(renderer.enabled, Is.True);
                Assert.That(AssetDatabase.GetAssetPath(renderer.sprite), Is.EqualTo("Assets/Sprites/PulseBeacon/display.png"));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }
    }
}
