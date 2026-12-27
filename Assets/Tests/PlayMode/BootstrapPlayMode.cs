using NUnit.Framework;
using UnityEngine.SceneManagement;
public class BootstrapPlayMode
{
    [UnityEngine.TestTools.UnityTest] public System.Collections.IEnumerator LoadsEntryScene()
    {
        yield return SceneManager.LoadSceneAsync(0);
        Assert.IsTrue(SceneManager.GetSceneByBuildIndex(0).isLoaded);
    }
}
