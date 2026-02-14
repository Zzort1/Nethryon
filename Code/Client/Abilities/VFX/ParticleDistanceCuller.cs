using UnityEngine;

public class ParticleDistanceCuller : MonoBehaviour
{
    public float maxRenderDistance = 100f; // Set your desired max distance
    public Transform cameraTransform;
    public ParticleSystem particleSys;

    void Start()
    {
        cameraTransform = Camera.main.transform;
        particleSys = GetComponent<ParticleSystem>();
    }

    void Update()
    {
        if (Vector3.Distance(transform.position, cameraTransform.position) > maxRenderDistance)
        {
            if (particleSys.isPlaying)
            {
                particleSys.Stop();
                particleSys.Pause();
            }
        }
        else
        {
            if (!particleSys.isPlaying)
            {
                particleSys.Play();
            }
        }
    }
}