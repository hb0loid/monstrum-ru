using UnityEngine;

namespace MonstrumRu
{
    // Пропуск заставки Junkfish + предупреждения (один ролик SplashMovie).
    // Вызывается из SplashMovie.Update / SplashMovie.OnGUI (вставлены патчером).
    public static class SplashSkip
    {
        const string Prompt = "НАЖМИТЕ ЛЮБУЮ КНОПКУ, ЧТОБЫ ПРОПУСТИТЬ";
        static bool skipped, started, finished;
        static float shownAt = -1f;
        static Font font;
        static GUIStyle style;

        public static void Tick(MonoBehaviour host, MovieTexture mov)
        {
            Voice.Ensure();
            FitScreen(host.transform);
            if (finished || mov == null) return;
            if (mov.isPlaying) started = true;
            else if (started && !skipped) { finished = true; return; }

            if (!skipped && Time.timeSinceLevelLoad > 0.3f && Input.anyKeyDown)
            {
                skipped = true;
                if (!started) { host.CancelInvoke("BeginMovie"); host.SendMessage("BeginMovie"); }
            }
            if (skipped && mov.isPlaying)
            {
                mov.Stop();
                foreach (var a in Object.FindObjectsOfType<AudioSource>()) a.Stop();
                finished = true;
            }
        }

        // Ролик 16:9 на всю высоту экрана при любом угле обзора (он берётся из настроек игрока).
        static void FitScreen(Transform plane)
        {
            Camera cam = null;
            foreach (var c in Camera.allCameras) if (c.cullingMask != 0 && (cam == null || c.depth > cam.depth)) cam = c;
            if (cam == null || cam.orthographic) return;
            float dist = Vector3.Dot(plane.position - cam.transform.position, cam.transform.forward);
            if (dist <= 0f) return;
            float h = 2f * dist * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / 10f * 1.002f;   // Plane = 10x10
            plane.localScale = new Vector3(h * 16f / 9f, plane.localScale.y, h);
        }

        public static void Gui()
        {
            if (finished || skipped) return;
            if (shownAt < 0f) shownAt = Time.realtimeSinceStartup;
            float a = Mathf.Clamp01((Time.realtimeSinceStartup - shownAt - 0.5f) / 1.0f) * 0.8f;
            if (a <= 0f) return;
            if (style == null)
            {
                font = Font.CreateDynamicFontFromOSFont(new[] { "Cinzel", "Trajan Pro", "Times New Roman", "Georgia" }, 32);
                style = new GUIStyle();
                style.font = font;
                style.alignment = TextAnchor.LowerRight;
            }
            style.fontSize = Mathf.Max(12, Mathf.RoundToInt(Screen.height * 0.016f));
            style.normal.textColor = new Color(0.78f, 0.78f, 0.78f, a);
            float m = Screen.height * 0.04f;
            GUI.Label(new Rect(m, m, Screen.width - 2 * m, Screen.height - 2 * m), Prompt, style);
        }
    }
}
