using UnityEngine;
using UnityEngine.UI;

namespace MonstrumRu
{
    public static class MenuLabels
    {
        public static string KeyName(string name)
        {
            switch (name)
            {
                case "space":
                case "Space": return "Пробел";
                case "None": return "Нет";
                case "Mouse0": return "ЛКМ";
                case "Mouse1": return "ПКМ";
                case "Mouse2": return "СКМ";
                case "Return": return "Enter";
                case "UpArrow": return "Вверх";
                case "DownArrow": return "Вниз";
                case "LeftArrow": return "Влево";
                case "RightArrow": return "Вправо";
                case "Left Control":
                case "LeftControl": return "Лев. Ctrl";
                case "Right Control":
                case "RightControl": return "Прав. Ctrl";
                case "LeftShift": return "Лев. Shift";
                case "RightShift": return "Прав. Shift";
                case "LeftAlt": return "Лев. Alt";
                case "RightAlt": return "Прав. Alt";
                default: return name;
            }
        }

        internal static bool Apply(Text label)
        {
            var parent = label.transform.parent;
            if (parent == null) return false;
            var text = label.text.Trim();
            var rect = label.rectTransform;
            if (label.gameObject.scene.buildIndex == 3 && parent.parent != null &&
                parent.parent.name == "OptionsButtons" &&
                (parent.name == "GraphicsButton" || parent.name == "AudioButton" || parent.name == "ControlsButton"))
            {
                label.resizeTextForBestFit = false;
                label.fontSize = 76;
                label.alignment = TextAnchor.MiddleCenter;
                label.horizontalOverflow = HorizontalWrapMode.Overflow;
                label.verticalOverflow = VerticalWrapMode.Overflow;
                return true;
            }
            if (parent.name == "AdvancedButton" && text == "Дополнительно")
            {
                var button = (RectTransform)parent;
                label.resizeTextForBestFit = false;
                label.alignment = TextAnchor.MiddleCenter;
                label.horizontalOverflow = HorizontalWrapMode.Overflow;
                label.verticalOverflow = VerticalWrapMode.Overflow;
                var settings = label.GetGenerationSettings(rect.rect.size);
                var generator = new TextGenerator();
                float width = generator.GetPreferredWidth(text, settings) / label.pixelsPerUnit;
                float available = (button.rect.width * 0.88f) / Mathf.Abs(rect.localScale.x);
                if (width > available && available > 0f)
                    label.fontSize = Mathf.Max(1, Mathf.FloorToInt(label.fontSize * available / width));
                return true;
            }

            if (parent.name == "AdvancedOptions" && text == "Дополнительные настройки")
            {
                label.alignment = TextAnchor.MiddleCenter;
                rect.anchoredPosition = new Vector2(0f, rect.anchoredPosition.y);
            }
            else
            {
                switch (text)
                {
                    case "Инвертировать управление": label.text = "Инверсия X"; break;
                    case "Инвертировать управление по оси Y": label.text = "Инверсия Y"; break;
                    case "Чувствительность мыши":
                        label.text = "Чувств. мыши";
                        if (label.gameObject.scene.buildIndex == 3) label.fontSize = 80;
                        break;
                    case "Пригнуться влево": label.text = "Наклон влево"; break;
                    case "Пригнуться вправо": label.text = "Наклон вправо"; break;
                    default: return false;
                }
            }

            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            return true;
        }
    }
}
