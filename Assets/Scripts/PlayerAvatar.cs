using UnityEngine;

// Put on the capsule that stands for another player, so a shot that hits
// it knows which player was hit. NetManager adds this automatically.
public class PlayerAvatar : MonoBehaviour
{
    public int id;
}
