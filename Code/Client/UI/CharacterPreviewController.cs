using UnityEngine;

public class CharacterPreviewController : MonoBehaviour
{
    public Transform previewAnchor; // Assign CharacterPreviewAnchor in Inspector
    private GameObject currentPreview;

    public void SetShape(ShapeType shape)
    {
        GameState.Instance.selectedShape = shape;
        RefreshPreview();
    }

    public void SetColor(Color color)
    {
        GameState.Instance.selectedColor = color;
        if (currentPreview != null)
            ApplyColor(currentPreview, color);
    }

    private void Start()
    {
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        if (currentPreview != null) Destroy(currentPreview);
        var prefab = GameState.Instance.GetSelectedPrefab();
        currentPreview = Instantiate(prefab, previewAnchor.position, Quaternion.identity, previewAnchor);
        ApplyColor(currentPreview, GameState.Instance.selectedColor);
    }

    private void ApplyColor(GameObject go, Color color)
    {
        foreach (var r in go.GetComponentsInChildren<Renderer>())
        {
            // creates instance at runtime so we don't overwrite shared material
            r.material = new Material(r.material);
            r.material.color = color;
        }
    }
}
