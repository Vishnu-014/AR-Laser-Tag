using UnityEngine;

// Attach to any GameObject (e.g. an empty "Game" object).
// Hook Shoot() to a UI Button's OnClick.
public class Shooter : MonoBehaviour
{
    public Camera arCamera;      // the camera inside XR Origin
    public float range = 30f;    // metres
    public int damage = 20;

    public void Shoot()
    {
        // Ray from the centre of the screen (the crosshair).
        Ray ray = arCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));

        if (Physics.Raycast(ray, out RaycastHit hit, range))
        {
            Target t = hit.collider.GetComponentInParent<Target>();
            if (t != null)
            {
                t.TakeDamage(damage);
            }
        }
    }
}
