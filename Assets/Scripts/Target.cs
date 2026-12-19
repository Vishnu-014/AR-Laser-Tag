using UnityEngine;

// Attach to a Cube prefab (needs a Collider, which a Cube has by default).
public class Target : MonoBehaviour
{
    public int health = 100;

    public void TakeDamage(int amount)
    {
        health -= amount;
        Debug.Log($"{name} health = {health}");

        if (health <= 0)
        {
            Destroy(gameObject);
        }
    }
}
