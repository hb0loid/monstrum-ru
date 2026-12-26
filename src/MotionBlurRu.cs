using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace MonstrumRu
{
    // Размытие в движении: кадр мира размывается вдоль поворота камеры. Руки и интерфейс рисуют другие камеры, они остаются чёткими.
    // Шейдер берётся у свечения (BloomAndLensFlares) на той же камере: собственных шейдеров размытия в сборке игры нет.
    public class MotionBlurRu : MonoBehaviour
    {
        const string Key = "MonstrumRu.MotionBlurLevel";
        static readonly float[] Power = { 0f, 0.25f, 0.5f, 1f };
        static readonly string[] Names = { "выкл", "слабое", "среднее", "сильное" };
        const float Exposure = 1f / 60f;      // «выдержка» на полной силе, с: длина следа не зависит от частоты кадров
        const float MaxTrail = 0.06f;         // на полной силе не длиннее 6 % ширины экрана
        static int state = -1;
        public static int Level
        {
            get { if (state < 0) state = Mathf.Clamp(PlayerPrefs.GetInt(Key, 2), 0, 3); return state; }
            set { state = value; PlayerPrefs.SetInt(Key, state); PlayerPrefs.Save(); }
        }

        Camera cam;
        Material mat, add, mul, ui;
        CommandBuffer held;                   // силуэт рук и предмета в них
        RenderTexture mask;
        Renderer[] body = new Renderer[0], item = new Renderer[0];
        InventoryItem lastItem;
        float refreshAt;
        PlayerLayers2 layers;
        readonly System.Collections.Generic.List<Mesh> baked = new System.Collections.Generic.List<Mesh>();
        Quaternion last;
        bool hasLast;
        float blend;                          // плавное включение: 0 — исходный кадр, 1 — размытый
        Vector2 velocity, trail;              // доли экрана: в секунду и за кадр

        public static void Attach()
        {
            foreach (var c in Resources.FindObjectsOfTypeAll<Camera>())
                if (c != null && c.name == "CameraMain" && c.gameObject.scene.IsValid() && c.GetComponent<MotionBlurRu>() == null)
                    c.gameObject.AddComponent<MotionBlurRu>();
        }

        static Shader FromBloom(Component bloom, string field, string name)
        {
            if (bloom != null)
            {
                var f = bloom.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var found = ReferenceEquals(f, null) ? null : f.GetValue(bloom) as Shader;
                if (found != null) return found;
            }
            return Shader.Find(name);
        }
        static Material Make(Shader shader)
        {
            return shader != null && shader.isSupported ? new Material(shader) { hideFlags = HideFlags.HideAndDontSave } : null;
        }
        void Awake()
        {
            cam = GetComponent<Camera>();
            var bloom = GetComponent("BloomAndLensFlares");
            mat = Make(FromBloom(bloom, "separableBlurShader", "Hidden/SeparableBlurPlus"));
            if (mat == null) { Debug.Log("MonstrumRu motion blur: no shader"); enabled = false; return; }
            add = Make(FromBloom(bloom, "addBrightStuffOneOneShader", "Hidden/BlendOneOne"));
            mul = Make(FromBloom(bloom, "screenBlendShader", "Hidden/Blend"));
            ui = Make(Shader.Find("UI/Default"));
            if (add == null || mul == null || mul.passCount < 4 || ui == null) { Debug.Log("MonstrumRu motion blur: no mask shaders"); return; }
            ui.SetVector("_ClipRect", new Vector4(-1e6f, -1e6f, 1e6f, 1e6f));
            ui.SetFloat("_ColorMask", 15f);
            held = new CommandBuffer { name = "RuHeldMask" };
            cam.AddCommandBuffer(CameraEvent.BeforeImageEffects, held);
        }
        void OnEnable() { hasLast = false; velocity = trail = Vector2.zero; }
        void OnDestroy()
        {
            if (held != null) { if (cam != null) cam.RemoveCommandBuffer(CameraEvent.BeforeImageEffects, held); held.Release(); }
            foreach (var m in new[] { mat, add, mul, ui }) if (m != null) Destroy(m);
            if (mask != null) { mask.Release(); Destroy(mask); }
            ClearCuts();
            foreach (var b in baked) if (b != null) Destroy(b);
        }

        void OnPreRender()
        {
            var now = transform.rotation;
            float dt = Time.deltaTime;
            if (hasLast && dt > 0f && Quaternion.Angle(last, now) < 45f)      // больше — это перенос камеры, а не поворот
            {
                var d = Quaternion.Inverse(now) * (last * Vector3.forward);
                float t = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 2f;
                var v = new Vector2(d.x / d.z / (t * cam.aspect), d.y / d.z / t) / dt;
                velocity = Vector2.Lerp(velocity, v, 1f - Mathf.Exp(-dt / 0.012f));   // сглаживает рывки мыши между кадрами
            }
            else velocity = Vector2.zero;
            last = now; hasLast = true;

            float power = Power[Level];
            trail = velocity * (Exposure * power);
            float len = new Vector2(trail.x, trail.y / cam.aspect).magnitude;
            if (Time.timeScale == 0f || len * cam.pixelWidth < 1f) trail = Vector2.zero;
            else if (len > MaxTrail * power) trail *= MaxTrail * power / len;
            blend = Mathf.Clamp01((len * cam.pixelWidth - 1f) / 6f);
            if (held != null) DrawHeld();
        }

        void DrawHeld()
        {
            held.Clear();
            if (trail == Vector2.zero) return;
            int w = Mathf.Max(1, cam.pixelWidth / 2), h = Mathf.Max(1, cam.pixelHeight / 2);
            if (mask == null || mask.width != w || mask.height != h)
            {
                if (mask != null) { mask.Release(); Destroy(mask); }
                mask = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { wrapMode = TextureWrapMode.Clamp };
            }
            if (Time.unscaledTime >= refreshAt && References.Player != null)
            {
                refreshAt = Time.unscaledTime + 1f;
                int layer = LayerMask.NameToLayer("Player");
                var list = new System.Collections.Generic.List<Renderer>();
                foreach (var r in References.Player.GetComponentsInChildren<Renderer>(true)) if (r.gameObject.layer == layer && Solid(r) && r.GetComponentInParent<InventoryItem>() == null) list.Add(r);
                body = list.ToArray();
                if (layers == null) layers = FindObjectOfType<PlayerLayers2>();
            }
            var current = References.Inventory != null ? References.Inventory.CurrentItem : null;
            if (current != lastItem)
            {
                lastItem = current;
                ClearCuts();
                item = current != null ? current.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
            }
            ui.color = Color.white;
            ui.mainTexture = Texture2D.whiteTexture;
            held.SetRenderTarget(mask);
            held.ClearRenderTarget(false, true, Color.clear);
            DrawBody();
            if (current != null) foreach (var r in item) Draw(r);
        }
        static bool Solid(Renderer r) { return r is MeshRenderer || r is SkinnedMeshRenderer; }
        static bool Seen(Renderer r) { return r != null && r.enabled && r.gameObject.activeInHierarchy && Solid(r); }
        // Прозрачная часть предмета (пламя горелки): в маску идёт рисунок с его прозрачностью, а не вся плоскость.
        sealed class Cut { public Mesh Mesh; public Material Mat; public Vector2[] Uv, Moved; }
        readonly System.Collections.Generic.Dictionary<Renderer, Cut> cuts = new System.Collections.Generic.Dictionary<Renderer, Cut>();
        bool DrawCut(Renderer r)
        {
            var own = r.sharedMaterial;
            if (own == null || own.renderQueue <= 2450 || own.mainTexture == null) return false;
            Cut c;
            if (!cuts.TryGetValue(r, out c))
            {
                c = new Cut();
                var filter = r.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null && filter.sharedMesh.isReadable)
                {
                    c.Mesh = Instantiate(filter.sharedMesh);
                    c.Mesh.hideFlags = HideFlags.HideAndDontSave;
                    c.Uv = c.Mesh.uv; c.Moved = new Vector2[c.Uv.Length];
                    c.Mat = new Material(ui) { hideFlags = HideFlags.HideAndDontSave };
                    c.Mat.color = Color.white;
                    c.Mat.SetVector("_TextureSampleAdd", new Vector4(1f, 1f, 1f, 0f));
                }
                cuts[r] = c;
            }
            if (c.Mesh == null) return true;                  // форму не узнать: лучше лёгкий след, чем вырезанный прямоугольник
            var k = own.mainTextureScale; var o = own.mainTextureOffset;
            for (int i = 0; i < c.Uv.Length; i++) c.Moved[i] = new Vector2(c.Uv[i].x * k.x + o.x, c.Uv[i].y * k.y + o.y);
            c.Mesh.uv = c.Moved;
            c.Mat.mainTexture = own.mainTexture;
            for (int i = 0; i < c.Mesh.subMeshCount; i++) held.DrawMesh(c.Mesh, r.localToWorldMatrix, c.Mat, i, 0);
            return true;
        }
        void ClearCuts()
        {
            foreach (var c in cuts.Values) { if (c.Mesh != null) Destroy(c.Mesh); if (c.Mat != null) Destroy(c.Mat); }
            cuts.Clear();
        }
        void Draw(Renderer r)
        {
            if (!Seen(r) || DrawCut(r)) return;
            int n = r.sharedMaterials.Length;
            for (int i = 0; i < n; i++) held.DrawRenderer(r, ui, i, 0);
        }
        void DrawBody()
        {
            // Ноги рисует только основная камера. В маске их быть не должно, иначе при повороте они исчезнут.
            Transform l1 = layers != null && layers.leg1 != null ? layers.leg1.transform : null;
            Transform l2 = layers != null && layers.leg2 != null ? layers.leg2.transform : null;
            Vector3 s1 = l1 != null ? l1.localScale : Vector3.one, s2 = l2 != null ? l2.localScale : Vector3.one;
            if (l1 != null) l1.localScale = Vector3.zero;
            if (l2 != null) l2.localScale = Vector3.zero;
            int used = 0;
            foreach (var r in body)
            {
                var skin = r as SkinnedMeshRenderer;
                if (skin == null || skin.sharedMesh == null) { Draw(r); continue; }
                if (!Seen(r)) continue;
                if (used == baked.Count) baked.Add(new Mesh { hideFlags = HideFlags.HideAndDontSave });
                var mesh = baked[used++];
                skin.BakeMesh(mesh);
                var at = Matrix4x4.TRS(skin.transform.position, skin.transform.rotation, Vector3.one);
                for (int i = 0; i < mesh.subMeshCount; i++) held.DrawMesh(mesh, at, ui, i, 0);
            }
            if (l1 != null) l1.localScale = s1;
            if (l2 != null) l2.localScale = s2;
        }

        static RenderTexture Temp(int w, int h, RenderTextureFormat format, RenderTextureReadWrite rw)
        {
            var t = RenderTexture.GetTemporary(w, h, 0, format, rw);
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Bilinear;
            return t;
        }
        static RenderTexture Like(RenderTexture t) { return Temp(t.width, t.height, t.format, t.sRGB ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear); }

        void OnRenderImage(RenderTexture src, RenderTexture dst)
        {
            if (trail == Vector2.zero) { Graphics.Blit(src, dst); return; }
            if (held == null || mask == null) { Smear(src, dst); return; }

            // Мир размывается так, будто рук и предмета нет: их пиксели выброшены, а сумма поделена на долю оставшихся.
            // Деления в шейдерах игры нет, поэтому C / (1 - m) считается рядом C * (1 + m)(1 + m²)(1 + m⁴)…
            // Там, где под следом почти один предмет, цвет берётся из широкого размытия фона вокруг. Чёткий предмет рисует вторая камера.
            mask.filterMode = FilterMode.Bilinear;
            var m = Like(mask); var hole = Like(mask);
            float px = 0.4f / mask.width;
            Pass(mask, hole, new Vector2(px, 0f));
            Pass(hole, m, new Vector2(0f, px * cam.aspect));
            Sum(m, hole, true, 4f);                           // силуэт с запасом в пару пикселей на сглаженный край
            Graphics.SetRenderTarget(m); GL.Clear(false, true, Color.white);
            ui.color = Color.black;
            Graphics.Blit(hole, m, ui);                       // обратная маска
            var world = Like(src); var c = Like(src);
            Mul(src, m, world);                               // мир без предмета

            int qw = src.width / 4, qh = src.height / 4;
            var rw = src.sRGB ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear;
            var far = Temp(qw, qh, src.format, rw); var far2 = Temp(qw, qh, src.format, rw);
            var fm = Temp(qw, qh, mask.format, RenderTextureReadWrite.Linear); var fm2 = Temp(qw, qh, mask.format, RenderTextureReadWrite.Linear);
            Graphics.Blit(world, far); Graphics.Blit(hole, fm);
            foreach (float r in new[] { 0.016f, 0.006f, 0.002f }) { Wide(far, far2, r); Wide(fm, fm2, r); }
            for (int i = 0; i < 5; i++)
            {
                Mul(far, fm, far2); Sum(far2, far, false, 1f);
                Mul(fm, fm, fm2); var x = fm; fm = fm2; fm2 = x;
            }

            var plain = Temp(qw, qh, src.format, rw);          // глубоко внутри силуэта фона рядом нет: там обычное размытие кадра
            Graphics.Blit(src, plain); Smear(plain, far2);
            Mul(far2, fm, plain); Sum(plain, far, false, 1f);
            RenderTexture.ReleaseTemporary(plain);

            Smear(world, c);
            Smear(hole, m);
            for (int i = 0; i < 2; i++)                       // то же деление для самого следа: цвет у края берётся из соседних точек
            {
                Mul(c, m, world); Sum(world, c, false, 1f);
                Mul(m, m, hole); var x = m; m = hole; hole = x;
            }
            Mul(far, m, world);
            Sum(world, c, false, 1f);
            if (blend < 1f) { Sum(src, world, true, 1f - blend); Sum(c, world, false, blend); Graphics.Blit(world, dst); }
            else Graphics.Blit(c, dst);
            foreach (var t in new[] { m, hole, world, c, far, far2, fm, fm2 }) RenderTexture.ReleaseTemporary(t);
        }
        void Mul(RenderTexture a, RenderTexture b, RenderTexture to)
        {
            mul.SetTexture("_ColorBuffer", b);
            Graphics.Blit(a, to, mul, 3);
        }
        // Прибавляет what * k к to.
        void Sum(RenderTexture what, RenderTexture to, bool clear, float k)
        {
            if (clear) { Graphics.SetRenderTarget(to); GL.Clear(false, true, Color.clear); }
            add.SetFloat("_Intensity", k);
            Graphics.Blit(what, to, add);
        }
        void Wide(RenderTexture t, RenderTexture spare, float r)
        {
            Pass(t, spare, new Vector2(r, 0f));
            Pass(spare, t, new Vector2(0f, r * cam.aspect));
        }
        void Smear(RenderTexture from, RenderTexture to)
        {
            // Шейдер берёт точки на ±1, 2, 3 и 5 шагах; второй и третий проходы заполняют промежутки между ними.
            var step = trail / 10f;
            var a = Like(from); var b = Like(from);
            Pass(from, a, step);
            Pass(a, b, step / 3f);
            Pass(b, to, step / 9f);
            RenderTexture.ReleaseTemporary(a);
            RenderTexture.ReleaseTemporary(b);
        }
        void Pass(RenderTexture from, RenderTexture to, Vector2 step)
        {
            mat.SetVector("offsets", new Vector4(step.x, step.y, 0f, 0f));
            Graphics.Blit(from, to, mat);
        }

        // ---------- галочка в «Дополнительных настройках» ----------
        static void Show(Text mark, Text label)
        {
            if (mark != null) mark.text = Level > 0 ? "X" : "";
            if (label != null) label.text = "Размытие в движении: " + Names[Level];
        }
        public static void AddCheckbox(Button sample)
        {
            var parent = sample.transform.parent;
            if (parent == null || parent.name != "AdvancedOptions" || parent.Find("RuMotionBlurButton") != null) return;
            for (var p = parent; p != null; p = p.parent) if (p.name.StartsWith("Oculus")) return;
            var from = (RectTransform)sample.transform;
            var go = (GameObject)Instantiate(sample.gameObject, parent, false);
            go.name = "RuMotionBlurButton";
            go.transform.SetSiblingIndex(sample.transform.GetSiblingIndex() + 1);
            foreach (var et in go.GetComponentsInChildren<UnityEngine.EventSystems.EventTrigger>(true)) Destroy(et);
            Text mark = null, label = null;
            foreach (var t in go.GetComponentsInChildren<Text>(true)) if (t.name == "Text") mark = t; else label = t;
            if (label != null) label.horizontalOverflow = HorizontalWrapMode.Overflow;
            var button = go.GetComponent<Button>();
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(() => { Level = (Level + 1) % 4; Show(mark, label); });   // выкл → слабое → среднее → сильное
            Show(mark, label);

            var at = from.anchoredPosition;
            var exit = parent.Find("ExitButton") as RectTransform;
            float floor = exit != null ? exit.anchoredPosition.y + exit.sizeDelta.y / 2f + 13f : -1000f;
            if (at.y - 40f >= floor) at.y -= 40f;
            else
            {   // в паузе кнопка выхода выше: ставим все галочки чуть плотнее
                string[] names = { "AliasingButton", "AnisotropicFilteringButton", "SSAOButton", "BloomButton", "FogButton", "VertexLitButton" };
                var top = parent.Find(names[0]) as RectTransform;
                if (top != null)
                {
                    float y0 = top.anchoredPosition.y, step = (y0 - floor) / names.Length;
                    for (int i = 0; i < names.Length; i++)
                    {
                        var r = parent.Find(names[i]) as RectTransform;
                        if (r != null) r.anchoredPosition = new Vector2(r.anchoredPosition.x, y0 - step * i);
                    }
                    at.y = floor;
                }
            }
            ((RectTransform)go.transform).anchoredPosition = at;
        }
    }
}
