using UnityEngine;
using UnityEngine.XR.ARFoundation;

// Attach to the same "Game" object. Spawns targets around the player,
// but only once ARCore is actually tracking, so cubes don't get placed
// while the phone is still working out the room.
public class TargetSpawner : MonoBehaviour
{
    public Camera arCamera;
    public GameObject targetPrefab;   // your Cube with Target.cs
    public float interval = 3f;       // seconds between spawns
    public float minDistance = 4f;    // metres
    public float maxDistance = 8f;
    public int maxTargets = 5;        // stop spawning when this many exist

    float timer;

    void Update()
    {
        // Wait until ARCore has a stable position for the phone.
        if (ARSession.state != ARSessionState.SessionTracking) return;

        timer += Time.deltaTime;
        if (timer < interval) return;
        timer = 0f;

        if (FindObjectsByType<Target>(FindObjectsInactive.Exclude).Length >= maxTargets) return;

        // Random direction around the player on the ground plane.
        float angle = Random.Range(0f, 360f);
        float dist = Random.Range(minDistance, maxDistance);
        Vector3 dir = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;

        Vector3 pos = arCamera.transform.position + dir * dist;
        Instantiate(targetPrefab, pos, Quaternion.identity);
    }
}
