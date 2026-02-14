using UnityEngine;

public class SelectableShape : MonoBehaviour
{
    public ShapeType shapeType = ShapeType.Sphere;

    [Header("Highlight")]
    public float selectedScale = 1.15f;
    public float hoverScale = 1.08f;
    public Color highlightEmission = new Color(1f, 0.75f, 0.25f); // warm glow

    private Vector3 baseScale;
    private bool isSelected;
    private bool isHovered;

    // Cache renderers for color/emission tweaks
    private Renderer[] rends;
    private MaterialPropertyBlock mpb;

    void Awake()
    {
        baseScale = transform.localScale;
        rends = GetComponentsInChildren<Renderer>(true);
        mpb = new MaterialPropertyBlock();
        SetEmission(Color.black); // off initially
    }

    public void SetHovered(bool hovered)
    {
        if (isSelected) return; // selected visuals win
        isHovered = hovered;
        UpdateScale();
        SetEmission(hovered ? highlightEmission * 0.5f : Color.black);
    }

    public void SetSelected(bool selected)
    {
        isSelected = selected;
        UpdateScale();
        SetEmission(selected ? highlightEmission : (isHovered ? highlightEmission * 0.5f : Color.black));
    }

    private void UpdateScale()
    {
        if (isSelected)      transform.localScale = baseScale * selectedScale;
        else if (isHovered)  transform.localScale = baseScale * hoverScale;
        else                 transform.localScale = baseScale;
    }

    private void SetEmission(Color c)
    {
        foreach (var r in rends)
        {
            r.GetPropertyBlock(mpb);
            // For URP Lit: _EmissionColor is supported if Emission is enabled on the material.
            // If your mat doesn't show emission, you can still tint _BaseColor slightly instead.
            mpb.SetColor("_EmissionColor", c);
            r.SetPropertyBlock(mpb);
        }
    }
}
