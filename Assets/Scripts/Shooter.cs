using UnityEngine;

// Attach to the "Game" object. Hook Shoot() to the FIRE button's OnClick.
public class Shooter : MonoBehaviour
{
    public Camera arCamera;      // the camera inside XR Origin
    public NetManager net;       // set by LaserTag > 4 Add shooting
    public float range = 30f;    // metres
    public int damage = 20;      // damage to the red cubes

    public void Shoot()
    {
        // Ray from the centre of the screen (the crosshair).
        Ray ray = arCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));

        if (!Physics.Raycast(ray, out RaycastHit hit, range)) return;

        // Red practice cube?
        Target t = hit.collider.GetComponentInParent<Target>();
        if (t != null)
        {
            t.TakeDamage(damage);
            return;
        }

        // Another player?
        PlayerAvatar player = hit.collider.GetComponentInParent<PlayerAvatar>();
        if (player != null && net != null)
        {
            net.ReportHit(player.id);
        }
    }
}
