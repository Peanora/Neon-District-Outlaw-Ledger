using NUnit.Framework;
using UnityEngine.SceneManagement;
public class BootstrapEditMode
{
    [Test] public void HasBuildScene() { Assert.Greater(SceneManager.sceneCountInBuildSettings, 0); }
}
