using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

namespace MonstrumRu
{
    // Russian voice-over swap, subtitles and two extra rows in the Audio options.
    // Data: <Monstrum_Data>/MonstrumRu/voice/<clip>.ogg|.wav  and  subs/<clip>.<en|ru>.txt ("start<TAB>end<TAB>text" per line)
    public delegate void Act();
    public delegate string Lbl();
    public class Voice : MonoBehaviour
    {
        const string KeyLang = "MonstrumRu.VoiceRu", KeySubs = "MonstrumRu.Subs";
        const string IntroClip = "JF Logo";   // sound of the splash movie, always the new one
        static Voice inst;
        static readonly Dictionary<string, AudioClip> ru = new Dictionary<string, AudioClip>();
        static readonly Dictionary<string, List<Line>> subsEn = new Dictionary<string, List<Line>>();
        static readonly Dictionary<string, List<Line>> subsRu = new Dictionary<string, List<Line>>();
        static readonly List<Playing> playing = new List<Playing>();
        static string root;
        GUIStyle style;

        class Line { public float a, b; public string t; }
        class Playing { public AudioSource src; public List<Line> lines; }

        public static bool VoiceRu { get { return PlayerPrefs.GetInt(KeyLang, 1) == 1; } set { PlayerPrefs.SetInt(KeyLang, value ? 1 : 0); PlayerPrefs.Save(); } }
        public static bool Subs { get { return PlayerPrefs.GetInt(KeySubs, 1) == 1; } set { PlayerPrefs.SetInt(KeySubs, value ? 1 : 0); PlayerPrefs.Save(); } }

        public static void Ensure()
        {
            if (inst != null) return;
            var go = new GameObject("MonstrumRu.Voice");
            DontDestroyOnLoad(go);
            inst = go.AddComponent<Voice>();
        }

        // Replaces every AudioSource.Play() call in Assembly-CSharp.
        public static void Play(AudioSource s)
        {
            if (s == null) return;
            Ensure();
            var c = s.clip;
            if (c != null)
            {
                string name = c.name;
                AudioClip r = null;
                ru.TryGetValue(name, out r);
                if (r != null && c != r && !origs.ContainsKey(name)) origs[name] = c;
                bool useRu = (VoiceRu || name == IntroClip) && r != null;
                if (name == IntroClip) Debug.Log("MonstrumRu intro: " + (r != null ? r.length.ToString() : "-"));
                if (useRu) { r.name = name; if (s.clip != r) s.clip = r; }
                else if (r != null && c == r) { AudioClip en; if (origs.TryGetValue(name, out en)) s.clip = en; }
                List<Line> lines = null;
                if (useRu) subsRu.TryGetValue(name, out lines);
                if (lines == null) subsEn.TryGetValue(name, out lines);
                for (int i = playing.Count - 1; i >= 0; i--) if (playing[i].src == s) playing.RemoveAt(i);
                if (lines != null) playing.Add(new Playing { src = s, lines = lines });
            }
            s.Play();
        }
        static readonly Dictionary<string, AudioClip> origs = new Dictionary<string, AudioClip>();

        void Awake()
        {
            root = Path.Combine(Application.dataPath, "MonstrumRu");
            LoadSubs("en", subsEn); LoadSubs("ru", subsRu);
            StartCoroutine(LoadVoices());
            SceneManager.sceneLoaded += (sc, mode) =>
            {
                StartCoroutine(PatchMenusSoon());
                MotionBlurRu.Attach();
                if (mode == LoadSceneMode.Single && sc.buildIndex == 3)
                    StartCoroutine(FuelBarrelCaps.InstallWhenReady(root));
            };
            StartCoroutine(PatchMenusSoon());
        }

        static void LoadSubs(string lang, Dictionary<string, List<Line>> into)
        {
            var dir = Path.Combine(root, "subs");
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir, "*." + lang + ".txt"))
            {
                var key = Path.GetFileName(f); key = key.Substring(0, key.Length - lang.Length - 5);
                var list = new List<Line>();
                foreach (var raw in File.ReadAllLines(f))
                {
                    var p = raw.Split('\t');
                    if (p.Length < 3) continue;
                    float a, b;
                    if (!float.TryParse(p[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out a)) continue;
                    if (!float.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out b)) continue;
                    list.Add(new Line { a = a, b = b, t = p[2].Replace("\\n", "\n") });
                }
                if (list.Count > 0) into[key] = list;
            }
        }

        IEnumerator LoadVoices()
        {
            var dir = Path.Combine(root, "voice");
            if (!Directory.Exists(dir)) yield break;
            var files = new List<string>(Directory.GetFiles(dir));
            int intro = files.FindIndex(x => Path.GetFileNameWithoutExtension(x) == IntroClip);   // splash starts 4 s after launch: load its sound first
            if (intro > 0) { var x = files[intro]; files.RemoveAt(intro); files.Insert(0, x); }
            foreach (var f in files)
            {
                var ext = Path.GetExtension(f).ToLowerInvariant();
                AudioType t = ext == ".ogg" ? AudioType.OGGVORBIS : ext == ".wav" ? AudioType.WAV : AudioType.UNKNOWN;
                if (t == AudioType.UNKNOWN) continue;
                var www = new WWW("file:///" + f.Replace('\\', '/'));
                yield return www;
                if (!string.IsNullOrEmpty(www.error)) { Debug.Log("MonstrumRu voice: " + www.error); continue; }
                var clip = www.GetAudioClip(false, false, t);
                while (clip.loadState == AudioDataLoadState.Loading) yield return null;
                clip.name = Path.GetFileNameWithoutExtension(f);
                ru[clip.name] = clip;
            }
        }

        // cap frame rate: uncapped menus / background running can make the GPU misbehave
        float fpsCheck; static bool focused = true;
        void OnApplicationFocus(bool f) { focused = f; fpsCheck = 0f; }
        void Update()
        {
            if (Time.unscaledTime < fpsCheck) return;
            fpsCheck = Time.unscaledTime + 1f;
            int hz = Screen.currentResolution.refreshRate; if (hz <= 0) hz = 60;
            Application.targetFrameRate = focused ? hz : 20;
        }

        // ---------- subtitles ----------
        void OnGUI()
        {
            if (!Subs || playing.Count == 0) return;
            string text = null;
            for (int i = playing.Count - 1; i >= 0; i--)
            {
                var p = playing[i];
                if (p.src == null || (!p.src.isPlaying && !AudioListener.pause && p.src.time <= 0f)) { playing.RemoveAt(i); continue; }
                float t = p.src.time;
                foreach (var l in p.lines) if (t >= l.a && t < l.b) { text = l.t; break; }
                if (text != null) break;
            }
            if (text == null) return;
            if (style == null)
            {
                style = new GUIStyle { alignment = TextAnchor.LowerCenter, wordWrap = true };
            }
            if (style.font == null)
                style.font = FindGameFont();
            style.fontSize = 2 * Mathf.Max(14, (int)(Screen.height * 0.032f));
            float w = Screen.width * 0.7f, h = Screen.height * 0.4f;
            var r = new Rect((Screen.width - w) / 2f, Screen.height * 0.875f - h, w, h);
            style.normal.textColor = new Color(0, 0, 0, 0.85f);
            int o = Mathf.Max(1, style.fontSize / 16);
            for (int dx = -o; dx <= o; dx += o) for (int dy = -o; dy <= o; dy += o)
                    if (dx != 0 || dy != 0) GUI.Label(new Rect(r.x + dx, r.y + dy, r.width, r.height), text, style);
            style.normal.textColor = Color.white;
            GUI.Label(r, text, style);
        }

        internal static Font FindGameFont()
        {
            foreach (var font in Resources.FindObjectsOfTypeAll<Font>())
                if (font.name == "rm_typerighter_medium") return font;
            return null;
        }

        // ---------- options menu ----------
        IEnumerator PatchMenusSoon()
        {
            yield return null;
            // Russian words are longer: let short labels/titles overflow instead of vanishing
            foreach (var t in Resources.FindObjectsOfTypeAll<Text>())
            {
                if (t == null || !t.gameObject.scene.IsValid() || string.IsNullOrEmpty(t.text)) continue;
                if (MenuLabels.Apply(t)) continue;
                var pb = t.transform.parent != null ? t.transform.parent.GetComponent<Selectable>() : null;
                if (pb != null && t.name != "Text" && ((RectTransform)pb.transform).sizeDelta.x <= 40f)
                {   // checkbox caption: one line, right-aligned, vertically centred just left of the box
                    t.text = t.text.TrimEnd('\n', '\r', ' ');
                    t.resizeTextForBestFit = false;
                    t.alignment = TextAnchor.MiddleRight;
                    t.horizontalOverflow = HorizontalWrapMode.Overflow; t.verticalOverflow = VerticalWrapMode.Overflow;
                    var cr = (RectTransform)t.transform; var br = (RectTransform)pb.transform;
                    cr.anchorMin = cr.anchorMax = new Vector2(0.5f, 0.5f); cr.pivot = new Vector2(1f, 0.5f);
                    cr.sizeDelta = new Vector2(10f, 30f);
                    cr.anchoredPosition = new Vector2(-br.sizeDelta.x / 2f - 10f, 0f);
                    continue;
                }
                if (t.name == "Text" && pb != null && t.text != "X")
                {   // main label of a button / dropdown: shrink to fit the button
                    if (!t.resizeTextForBestFit) { t.resizeTextMaxSize = t.fontSize; t.resizeTextMinSize = Mathf.Max(6, t.fontSize / 3); t.resizeTextForBestFit = true; }
                    t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Truncate;
                    continue;
                }
                if (t.fontSize >= 50 && t.text.Length > 0 && t.text.Length < 40 && t.text.Trim().IndexOf('\n') < 0 && t.GetComponentInParent<Canvas>() != null && t.GetComponentInParent<Canvas>().name.IndexOf("Canvas") >= 0) t.horizontalOverflow = HorizontalWrapMode.Overflow;   // headers stay on one line
                t.verticalOverflow = VerticalWrapMode.Overflow;
                if (t.text.Trim().IndexOf(' ') < 0) t.horizontalOverflow = HorizontalWrapMode.Overflow;
            }
            // FOV value number overlaps the longer Russian label: move the number right, keep the label in place
            foreach (var t in Resources.FindObjectsOfTypeAll<Text>())
            {
                if (t == null || !t.gameObject.scene.IsValid() || t.name != "Text" || t.transform.parent == null || t.transform.parent.name != "FOV") continue;
                var rt = (RectTransform)t.transform; var lab = t.transform.Find("Text") as RectTransform;
                if (lab == null || rt.anchoredPosition.x > 200f) continue;
                rt.anchoredPosition += new Vector2(45f, 0f); lab.anchoredPosition -= new Vector2(45f, 0f);
            }
            foreach (var tm in Resources.FindObjectsOfTypeAll<TextMesh>())
                if (tm != null && tm.text == "Завдання") tm.text = "Задачи";
            // graphics quality presets: wider buttons (as wide as Gamma/Advanced)
            foreach (var b in Resources.FindObjectsOfTypeAll<Button>())
            {
                if (b == null || !b.gameObject.scene.IsValid()) continue;
                if (b.name == "ResetFOVButton") { var fr = (RectTransform)b.transform; if (fr.sizeDelta.x < 220f) { fr.sizeDelta = new Vector2(220f, fr.sizeDelta.y); fr.anchoredPosition += new Vector2(25f, 0f); foreach (var ft in b.GetComponentsInChildren<Text>(true)) { ft.resizeTextForBestFit = false; ft.fontSize = Mathf.Max(10, (int)(ft.fontSize * 0.8f)); ft.horizontalOverflow = HorizontalWrapMode.Overflow; ft.verticalOverflow = VerticalWrapMode.Overflow; } } }
                var par = b.transform.parent;
                if ((b.name == "GammaMenuButton" || b.name == "BrightnessMenuButton" || b.name == "AdvancedButton") && par != null && par.Find("Default") != null)
                {   // line up with the presets column
                    var gr = (RectTransform)b.transform;
                    { var dft = (RectTransform)par.Find("Default"); var hi = (RectTransform)dft.Find("High"); float x = dft.anchoredPosition.x + (hi != null ? hi.anchoredPosition.x + (hi.sizeDelta.x < 160f ? 14f : 0f) : -110f); gr.anchoredPosition = new Vector2(x, gr.anchoredPosition.y); }
                    continue;
                }
                if (par == null || par.name != "Default" || par.Find("High") == null) continue;
                var rt = (RectTransform)b.transform;
                if (rt.sizeDelta.x < 160f)
                {
                    rt.sizeDelta = new Vector2(160f, rt.sizeDelta.y);
                    rt.anchoredPosition += new Vector2(14f, 12f);   // whole block a bit right and up
                }
                if (b.name == "Oculus") foreach (var ot in b.GetComponentsInChildren<Text>(true)) { ot.text = "Oculus"; ot.alignment = TextAnchor.MiddleCenter; }
            }
            foreach (var t in Resources.FindObjectsOfTypeAll<Text>())
            {   // "Предустановки качества" header follows the block
                if (t == null || !t.gameObject.scene.IsValid() || t.name != "Text" || t.transform.parent == null || t.transform.parent.name != "Default" || t.transform.parent.Find("High") == null) continue;
                if (t.GetComponent<Selectable>() != null || t.GetComponentInParent<Button>() != null) continue;
                var rt = (RectTransform)t.transform;
                if (rt.anchoredPosition.y > -30f && rt.anchoredPosition.y < -20f) rt.anchoredPosition += new Vector2(-14f, 12f);
            }
            foreach (var b in Resources.FindObjectsOfTypeAll<Button>())
                if (b != null && b.name == "VertexLitButton" && b.gameObject.scene.IsValid()) MotionBlurRu.AddCheckbox(b);
            foreach (var s in Resources.FindObjectsOfTypeAll<Slider>())
            {
                if (s.name != "MusicVolumeSlider" || !s.gameObject.scene.IsValid()) continue;
                var canvas = s.transform.parent;
                if (canvas == null || canvas.name != "AudioCanvas" || canvas.Find("RuVoiceButton") != null) continue;
                if (canvas.parent != null && canvas.parent.name == "Audio" && canvas.parent.parent != null && canvas.parent.parent.name == "OculusHUD") continue;
                var exit = canvas.Find("ExitButton");
                if (exit == null) continue;
                var ex = (RectTransform)exit;
                bool pause = ex.anchoredPosition.x > 100f;
                Vector2 pv, ps;
                if (pause) { pv = new Vector2(-ex.anchoredPosition.x, ex.anchoredPosition.y + 25f); ps = new Vector2(-ex.anchoredPosition.x, ex.anchoredPosition.y - 25f); }
                else { pv = new Vector2(ex.anchoredPosition.x, -128f); ps = new Vector2(ex.anchoredPosition.x, -172f); }
                MakeButton(ex, "RuVoiceButton", pv, () => VoiceRu = !VoiceRu, () => VoiceRu ? "ОЗВУЧКА: РУССКАЯ" : "ОЗВУЧКА: АНГЛИЙСКАЯ");
                MakeButton(ex, "RuSubsButton", ps, () => Subs = !Subs, () => Subs ? "СУБТИТРЫ: ВКЛЮЧЕНЫ" : "СУБТИТРЫ: ВЫКЛЮЧЕНЫ");
            }
        }

        static void MakeButton(RectTransform exit, string name, Vector2 pos, Act click, Lbl label)
        {
            var go = (GameObject)Instantiate(exit.gameObject, exit.parent, false);
            go.name = name;
            foreach (var et in go.GetComponentsInChildren<UnityEngine.EventSystems.EventTrigger>(true)) Destroy(et);
            var rt = (RectTransform)go.transform;
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(Mathf.Max(rt.sizeDelta.x, 320f), 42f);
            var txt = go.GetComponentInChildren<Text>(true);
            if (txt != null) { txt.horizontalOverflow = HorizontalWrapMode.Overflow; int fs0 = txt.resizeTextForBestFit ? txt.resizeTextMaxSize : txt.fontSize; txt.resizeTextForBestFit = false; txt.fontSize = Mathf.Max(10, (int)(fs0 * 0.55f)); txt.text = label(); }
            var b = go.GetComponent<Button>();
            if (b != null)
            {
                b.onClick = new Button.ButtonClickedEvent();
                b.onClick.AddListener(() => { click(); if (txt != null) txt.text = label(); });
            }
        }
    }
}
