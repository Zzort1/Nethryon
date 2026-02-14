using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Riviana.Client.UI
{
    public enum ActionBarOrientation
    {
        Horizontal,
        Vertical
    }

    public sealed class ActionBarRowUI : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        [SerializeField] private RectTransform rowRoot;
        [SerializeField] private GridLayoutGroup gridLayout;

        private readonly List<ActionBarSlotUI> _slots = new();
        private ActionBarManager _manager;
        private int _barIndex;
        private Vector2 _dragOffset;

        public IReadOnlyList<ActionBarSlotUI> Slots => _slots;

        public void Configure(RectTransform rowRoot, GridLayoutGroup gridLayout)
        {
            this.rowRoot = rowRoot;
            this.gridLayout = gridLayout;
        }

        public void Initialize(ActionBarManager manager, int barIndex, ActionBarSlotUI slotPrefab, int slotsPerBar, Sprite emptySprite)
        {
            _manager = manager;
            _barIndex = barIndex;

            if (rowRoot == null)
                rowRoot = transform as RectTransform;

            if (gridLayout == null)
                gridLayout = GetComponentInChildren<GridLayoutGroup>(true);

            _slots.Clear();

            for (int i = 0; i < slotsPerBar; i++)
            {
                var slot = Instantiate(slotPrefab, rowRoot != null ? rowRoot : transform);
                slot.name = $"Slot_{barIndex + 1}_{i + 1}";
                slot.gameObject.SetActive(true);
                slot.Initialize(manager, barIndex, i, emptySprite);
                _slots.Add(slot);
            }
            // Offset each row upward so bars don't overlap.
            // Assumes barsRoot/rowRoot is using anchored positioning (no VerticalLayoutGroup controlling it).
            if (rowRoot != null)
            {
                // Bar 0 stays where it is, bar 1 goes up by 52, etc.
                var p = rowRoot.anchoredPosition;
                rowRoot.anchoredPosition = new Vector2(p.x, p.y + (52f * barIndex));
            }
        }

        public void SetEnabled(bool enabled)
        {
            gameObject.SetActive(enabled);
        }

        public void SetOrientation(ActionBarOrientation orientation)
        {
            if (gridLayout == null)
                return;

            if (orientation == ActionBarOrientation.Horizontal)
            {
                gridLayout.constraint = GridLayoutGroup.Constraint.FixedRowCount;
                gridLayout.constraintCount = 1;
            }
            else
            {
                gridLayout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                gridLayout.constraintCount = 1;
            }
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (_manager == null || _manager.IsLocked)
                return;

            if (rowRoot == null)
                return;

            RectTransformUtility.ScreenPointToLocalPointInRectangle(rowRoot, eventData.position, eventData.pressEventCamera, out var local);
            _dragOffset = rowRoot.anchoredPosition - local;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_manager == null || _manager.IsLocked)
                return;

            if (rowRoot == null)
                return;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rowRoot.parent as RectTransform, eventData.position, eventData.pressEventCamera, out var local))
            {
                rowRoot.anchoredPosition = local + _dragOffset;
            }
        }

        public void OnEndDrag(PointerEventData eventData)
        {
        }
    }
}
