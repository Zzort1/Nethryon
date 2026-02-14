using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.InputSystem;   // new input system

public class TabNavigation : MonoBehaviour
{
    [Tooltip("Order of controls to cycle through when pressing Tab.")]
    [SerializeField] private List<Selectable> tabOrder = new List<Selectable>();

    [Tooltip("Button to trigger when Enter is pressed.")]
    [SerializeField] private Button loginButton;

    [Tooltip("Button to trigger when Escape is pressed.")]
    [SerializeField] private Button escapeButton;

    void Update()
    {
        var keyboard = Keyboard.current;
        if (keyboard == null)
            return;

        HandleTab(keyboard);
        HandleEnter(keyboard);
        HandleEscape(keyboard);
    }

    private void HandleTab(Keyboard keyboard)
    {
        if (!keyboard.tabKey.wasPressedThisFrame)
            return;

        if (tabOrder == null || tabOrder.Count == 0)
            return;

        bool backwards = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;

        GameObject current = EventSystem.current.currentSelectedGameObject;
        int index = -1;

        if (current != null)
            index = tabOrder.FindIndex(s => s != null && s.gameObject == current);

        // Nothing selected yet → start at first
        if (index == -1)
        {
            tabOrder[0].Select();
            return;
        }

        int nextIndex = backwards ? index - 1 : index + 1;

        // Wrap
        if (nextIndex < 0) nextIndex = tabOrder.Count - 1;
        if (nextIndex >= tabOrder.Count) nextIndex = 0;

        if (tabOrder[nextIndex] != null)
            tabOrder[nextIndex].Select();
    }

    private void HandleEnter(Keyboard keyboard)
    {
        bool enterPressed =
            (keyboard.enterKey != null && keyboard.enterKey.wasPressedThisFrame) ||
            (keyboard.numpadEnterKey != null && keyboard.numpadEnterKey.wasPressedThisFrame);

        if (!enterPressed || loginButton == null)
            return;

        loginButton.onClick.Invoke();
    }

    private void HandleEscape(Keyboard keyboard)
    {
        if (keyboard.escapeKey == null || !keyboard.escapeKey.wasPressedThisFrame)
            return;

        if (escapeButton == null)
            return;

        escapeButton.onClick.Invoke();
    }
}
