using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

public class quitgame : MonoBehaviour
{
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        // Disable VSync so Application.targetFrameRate takes effect
        QualitySettings.vSyncCount = 0;
        // Limit FPS to 90
        Application.targetFrameRate = 90;
    }

    // Update is called once per frame
    void Update()
    {
        // Quit on ESC key
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            Quit();
        }
    }

    private void Quit()
    {
#if UNITY_EDITOR
        // Stop play mode in the editor
        EditorApplication.isPlaying = false;
#else
        // Quit the application in builds
        Application.Quit();
#endif
    }
}
