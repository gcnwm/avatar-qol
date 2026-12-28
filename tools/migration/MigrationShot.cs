using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using com.hhotatea.avatar_pose_library.component;

public sealed class MigrationShot : EditorWindow
{
    Editor inspector;
    void OnGUI()
    {
        if (inspector) inspector.OnInspectorGUI();
    }

    public static void Take(GameObject go, string stage)
    {
        const int width = 540, height = 780;
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        var window = CreateInstance<MigrationShot>();
        var target = Instantiate(go);
        var previous = RenderTexture.active;
        var rt = RenderTexture.GetTemporary(width, height, 0);
        var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
        try
        {
            window.inspector = Editor.CreateEditor(target.GetComponent<AvatarPoseLibrary>());
            window.ShowPopup();
            window.position = new Rect(20, 20, width, height);
            var host = typeof(EditorWindow).GetField("m_Parent", flags).GetValue(window);
            var paint = host.GetType().GetMethod("RepaintImmediately", flags);
            paint.Invoke(host, null);
            paint.Invoke(host, null);
            host.GetType().GetMethod("GrabPixels", flags).Invoke(host, new object[] {rt, new Rect(0,0,width,height)});
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0,0,width,height), 0, 0);
            var pixels = tex.GetPixels32();
            for (int y = 0; y < height; y++)
                tex.SetPixels32(0, height - 1 - y, width, 1, pixels[(y * width)..((y + 1) * width)]);
            tex.Apply();
            File.WriteAllBytes(stage + ".png", tex.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            DestroyImmediate(tex);
            DestroyImmediate(window.inspector);
            window.Close();
            DestroyImmediate(target);
        }
    }
}
