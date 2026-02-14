using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Riviana.Client.UI
{
    public sealed class ActionBarBootstrap : MonoBehaviour
    {
        [Serializable]
        private struct AbilityIconEntry
        {
            public string abilityId;
            public Sprite icon;
        }

        [Header("Sprites")]
        [SerializeField] private Sprite emptySlotSprite;
        [SerializeField] private Color cooldownMaskColor = new(1f, 1f, 1f, 0.65f);
        [SerializeField] private List<AbilityIconEntry> abilityIcons = new();

        [Header("Layout")]
        [SerializeField] private Vector2 slotSize = new(48f, 48f);
        [SerializeField] private Vector2 slotSpacing = new(4f, 4f);
        [SerializeField] private Vector2 barsAnchor = new(0.5f, 0f);
        [SerializeField] private Vector2 barsPivot = new(0.5f, 0f);
        [SerializeField] private Vector2 barsPosition = new(0f, 80f);

        [Header("Layout Window")]
        [SerializeField] private Vector2 layoutWindowSize = new(420f, 320f);

        [Header("Bars")]
        [SerializeField, Range(1, 15)] private int maxBars = 5;
        [SerializeField, Range(1, 10)] private int slotsPerBar = 10;
        [SerializeField] private AbilityTrigger[] defaultTriggerOrder =
        {
            AbilityTrigger.GeneralSkill1,
            AbilityTrigger.GeneralSkill2,
            AbilityTrigger.GeneralSkill3,
            AbilityTrigger.GeneralSkill4,
            AbilityTrigger.Primary,
            AbilityTrigger.Secondary,
            AbilityTrigger.Ultimate
        };

        private void Awake()
        {
            BuildLayout();
        }

        private void BuildLayout()
        {
            var canvas = CreateCanvas("LayoutBarsCanvas", transform);
            var barsRoot = CreateRect("BarsRoot", canvas.transform, barsAnchor, barsAnchor, barsPivot, barsPosition, Vector2.zero);

            var slotTemplate = CreateSlotTemplate("SlotTemplate", transform, emptySlotSprite);
            slotTemplate.gameObject.SetActive(false);

            var rowTemplate = CreateRowTemplate("RowTemplate", transform, slotSize, slotSpacing);
            rowTemplate.gameObject.SetActive(false);

            var manager = gameObject.AddComponent<ActionBarManager>();
            manager.Configure(
                barsRoot: barsRoot,
                rowPrefab: rowTemplate,
                slotPrefab: slotTemplate,
                emptySprite: emptySlotSprite,
                dragCanvas: canvas,
                maxBarsOverride: maxBars,
                slotsPerBarOverride: slotsPerBar
            );
            // manager.SetAbilityIcons(BuildIconMap());
            manager.SetDefaultTriggerOrder(defaultTriggerOrder);

            var layoutWindow = CreateLayoutWindow(canvas.transform, manager);
            layoutWindow.CloseWindow();
        }

        private static Canvas CreateCanvas(string name, Transform parent)
        {
            var canvasObj = new GameObject(name, typeof(RectTransform));
            canvasObj.transform.SetParent(parent, false);

            var canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvasObj.AddComponent<CanvasScaler>();
            canvasObj.AddComponent<GraphicRaycaster>();

            return canvas;
        }

        private static RectTransform CreateRect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 anchoredPos, Vector2 sizeDelta)
        {
            var obj = new GameObject(name, typeof(RectTransform));
            var rect = obj.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = sizeDelta;
            return rect;
        }

        private ActionBarRowUI CreateRowTemplate(string name, Transform parent, Vector2 cellSize, Vector2 spacing)
        {
            var obj = new GameObject(name, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            var rect = obj.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(cellSize.x * slotsPerBar + spacing.x * (slotsPerBar - 1), cellSize.y);

            var grid = obj.AddComponent<GridLayoutGroup>();
            grid.cellSize = cellSize;
            grid.spacing = spacing;
            grid.childAlignment = TextAnchor.MiddleCenter;
            grid.constraint = GridLayoutGroup.Constraint.FixedRowCount;
            grid.constraintCount = 1;

            var row = obj.AddComponent<ActionBarRowUI>();
            row.Configure(rect, grid);
            return row;
        }

        private ActionBarSlotUI CreateSlotTemplate(string name, Transform parent, Sprite backgroundSprite)
        {
            var obj = new GameObject(name, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            var rect = obj.GetComponent<RectTransform>();
            rect.sizeDelta = slotSize;

            var background = obj.AddComponent<Image>();
            background.sprite = backgroundSprite;
            background.type = Image.Type.Sliced;

            var iconImage = CreateLayerImage(obj.transform, "Icon", backgroundSprite: null, Image.Type.Simple);
            iconImage.preserveAspect = true;

            var cooldownMask = CreateLayerImage(obj.transform, "CooldownMask", emptySlotSprite, Image.Type.Filled);
            cooldownMask.color = cooldownMaskColor;
            cooldownMask.fillMethod = Image.FillMethod.Radial360;
            cooldownMask.fillOrigin = (int)Image.Origin360.Top;
            cooldownMask.fillAmount = 0f;
            cooldownMask.raycastTarget = false;

            var cooldownText = CreateLabel(obj.transform, "CooldownText", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f));
            cooldownText.alignment = TextAlignmentOptions.Center;
            cooldownText.fontSize = 18f;

            var keyText = CreateLabel(obj.transform, "Keybind", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            keyText.rectTransform.anchoredPosition = new Vector2(4f, -4f);
            keyText.rectTransform.sizeDelta = new Vector2(40f, 20f);
            keyText.fontSize = 14f;
            keyText.alignment = TextAlignmentOptions.TopLeft;

            var abilitySlot = obj.AddComponent<AbilityHotBarSlotUI>();
            abilitySlot.ConfigureUI(iconImage, null, cooldownMask, cooldownText);

            var actionSlot = obj.AddComponent<ActionBarSlotUI>();
            actionSlot.Configure(abilitySlot, iconImage, background, keyText);

            return actionSlot;
        }

        private ActionBarLayoutWindow CreateLayoutWindow(Transform parent, ActionBarManager manager)
        {
            var panelObj = new GameObject("LayoutWindow", typeof(RectTransform));
            panelObj.transform.SetParent(parent, false);
            var panelRect = panelObj.GetComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0.5f, 0.5f);
            panelRect.anchorMax = new Vector2(0.5f, 0.5f);
            panelRect.pivot = new Vector2(0.5f, 0.5f);
            panelRect.sizeDelta = layoutWindowSize;

            var panelImage = panelObj.AddComponent<Image>();
            panelImage.color = new Color(0f, 0f, 0f, 0.7f);

            var contentRoot = new GameObject("LayoutControls", typeof(RectTransform));
            contentRoot.transform.SetParent(panelObj.transform, false);
            var contentRect = contentRoot.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 0f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.offsetMin = new Vector2(16f, 16f);
            contentRect.offsetMax = new Vector2(-16f, -16f);

            var layoutGroup = contentRoot.AddComponent<VerticalLayoutGroup>();
            layoutGroup.spacing = 8f;
            layoutGroup.childAlignment = TextAnchor.UpperLeft;
            layoutGroup.childControlHeight = true;
            layoutGroup.childControlWidth = true;
            layoutGroup.childForceExpandHeight = false;

            var lockToggle = CreateToggle("LockBarsToggle", contentRoot.transform, "Lock bars");
            var rebindToggle = CreateToggle("RebindToggle", contentRoot.transform, "Rebind keys");

            var barTogglePrefab = CreateToggle("BarToggleTemplate", contentRoot.transform, "Bar");
            barTogglePrefab.gameObject.SetActive(false);

            var dropdownPrefab = CreateDropdown("OrientationTemplate", contentRoot.transform);
            dropdownPrefab.gameObject.SetActive(false);

            var layoutWindow = panelObj.AddComponent<ActionBarLayoutWindow>();
            layoutWindow.Configure(manager, panelObj, lockToggle, rebindToggle, contentRoot.transform, barTogglePrefab, dropdownPrefab);
            return layoutWindow;
        }

        private static Toggle CreateToggle(string name, Transform parent, string label)
        {
            var toggleObj = new GameObject(name, typeof(RectTransform));
            toggleObj.transform.SetParent(parent, false);
            var toggle = toggleObj.AddComponent<Toggle>();

            var bgObj = new GameObject("Background", typeof(RectTransform));
            bgObj.transform.SetParent(toggleObj.transform, false);
            var bgImage = bgObj.AddComponent<Image>();
            bgImage.color = Color.white;
            toggle.targetGraphic = bgImage;

            var checkObj = new GameObject("Checkmark", typeof(RectTransform));
            checkObj.transform.SetParent(bgObj.transform, false);
            var checkImage = checkObj.AddComponent<Image>();
            checkImage.color = Color.green;
            toggle.graphic = checkImage;

            var labelObj = new GameObject("Label", typeof(RectTransform));
            labelObj.transform.SetParent(toggleObj.transform, false);
            var labelText = labelObj.AddComponent<TextMeshProUGUI>();
            labelText.text = label;
            labelText.fontSize = 16f;
            labelText.alignment = TextAlignmentOptions.Left;

            var layout = toggleObj.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 8f;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlHeight = false;
            layout.childControlWidth = false;

            return toggle;
        }

        private static TMP_Dropdown CreateDropdown(string name, Transform parent)
        {
            var dropdownObj = new GameObject(name, typeof(RectTransform));
            dropdownObj.transform.SetParent(parent, false);
            var dropdown = dropdownObj.AddComponent<TMP_Dropdown>();

            var labelObj = new GameObject("Label", typeof(RectTransform));
            labelObj.transform.SetParent(dropdownObj.transform, false);
            var labelText = labelObj.AddComponent<TextMeshProUGUI>();
            labelText.text = "Horizontal";
            labelText.fontSize = 16f;

            dropdown.targetGraphic = dropdownObj.AddComponent<Image>();
            dropdown.captionText = labelText;

            return dropdown;
        }

        private IEnumerable<(string abilityId, Sprite icon)> BuildIconMap()
        {
            foreach (var entry in abilityIcons)
            {
                if (string.IsNullOrWhiteSpace(entry.abilityId) || entry.icon == null)
                    continue;

                yield return (entry.abilityId, entry.icon);
            }
        }

        private static Image CreateLayerImage(Transform parent, string name, Sprite backgroundSprite, Image.Type imageType)
        {
            var obj = new GameObject(name, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            var rect = obj.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var image = obj.AddComponent<Image>();
            image.sprite = backgroundSprite;
            image.type = imageType;
            image.raycastTarget = false;
            return image;
        }

        private static TextMeshProUGUI CreateLabel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot)
        {
            var obj = new GameObject(name, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            var rect = obj.GetComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var label = obj.AddComponent<TextMeshProUGUI>();
            label.text = string.Empty;
            label.color = Color.white;
            label.raycastTarget = false;
            return label;
        }
    }
}
