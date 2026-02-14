using UnityEngine;
using UnityEngine.EventSystems;

public class SelectionManager : MonoBehaviour
{
    public Camera cam;                        // assign Main Camera
    public LayerMask selectionMask = ~0;      // optionally restrict to a "Selectable" layer
    public CharacterPreviewController preview; // drag your LobbyController (with CharacterPreviewController)

    private SelectableShape hovered;
    private SelectableShape selected;

    void Update()
    {
        // Ignore clicks when mouse is over UI
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
        {
            ClearHover();
            return;
        }

        Ray ray = cam.ScreenPointToRay(Input.mousePosition);
        if (Physics.Raycast(ray, out RaycastHit hit, 1000f, selectionMask))
        {
            var s = hit.collider.GetComponentInParent<SelectableShape>();
            if (s != hovered)
            {
                ClearHover();
                hovered = s;
                if (hovered != null) hovered.SetHovered(true);
            }
        }
        else
        {
            ClearHover();
        }

        if (Input.GetMouseButtonDown(0) && hovered != null)
        {
            Select(hovered);
        }
    }

    private void Select(SelectableShape s)
    {
        if (selected != null) selected.SetSelected(false);
        selected = s;
        selected.SetSelected(true);

        // Notify your preview/UI flow
        preview.SetShape(s.shapeType);
    }

    private void ClearHover()
    {
        if (hovered != null)
        {
            hovered.SetHovered(false);
            hovered = null;
        }
    }
}
