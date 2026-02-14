using UnityEngine;
using UnityEngine.SceneManagement;

public class LobbyUI : MonoBehaviour
{
    public CharacterPreviewController preview;

    public void OnPickSphere()   => preview.SetShape(ShapeType.Sphere);
    public void OnPickCapsule()  => preview.SetShape(ShapeType.Capsule);
    public void OnPickCylinder() => preview.SetShape(ShapeType.Cylinder);

    public void OnColorRed()   => preview.SetColor(Color.red);
    public void OnColorGreen() => preview.SetColor(Color.green);
    public void OnColorBlue()  => preview.SetColor(Color.blue);
    public void OnColorWhite() => preview.SetColor(Color.white);

    public void OnPlay()
    {
        // load the Game scene (make sure it's in Build Settings)
        SceneManager.LoadScene("Game");
    }
}
