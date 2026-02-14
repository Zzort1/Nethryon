using UnityEngine;

public enum ShapeType { Sphere, Capsule, Cylinder }

public class GameState : MonoBehaviour
{
    public static GameState Instance { get; private set; }

    [Header("Prefabs")]
    public GameObject spherePrefab;
    public GameObject capsulePrefab;
    public GameObject cylinderPrefab;

    [Header("Selection")]
    public ShapeType selectedShape = ShapeType.Sphere;
    public Color selectedColor = Color.white;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    public GameObject GetSelectedPrefab()
    {
        switch (selectedShape)
        {
            case ShapeType.Capsule:  return capsulePrefab;
            case ShapeType.Cylinder: return cylinderPrefab;
            default:                 return spherePrefab;
        }
    }
}
