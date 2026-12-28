using UnityEngine;
namespace PulseLink.UnityRuntime {
public readonly struct FollowGesture {public readonly float Time,Strength;public readonly Vector2 Direction;public FollowGesture(float t,Vector2 d,float s){Time=t;Direction=d;Strength=s;}}
public sealed class FollowSwipe
{
    private Vector2 sum;
    private float path, lastMotion, start, lastHit = -10;
    private bool latched;
    public void Reset() { sum = Vector2.zero; path = 0; latched = false; lastMotion = -10; lastHit = -10; }
    public bool Push(Vector2 delta, float realTime, float songTime, out FollowGesture gesture)
    {
        gesture = default;
        if (realTime - lastMotion > .10f)
        { sum = Vector2.zero; path = 0; latched = false; start = realTime; }
        if (delta.magnitude < .015f) return false;
        lastMotion = realTime;
        if (latched) return false;
        sum += delta;
        path += delta.magnitude;
        if (realTime - start > .45f)
        { sum = delta; path = delta.magnitude; start = realTime; }
        if (sum.magnitude < .6f || path <= 0 || sum.magnitude / path < .78f || realTime - lastHit < .25f) return false;
        gesture = new FollowGesture(songTime, sum.normalized, sum.magnitude);
        latched = true;
        lastHit = realTime;
        return true;
    }
}

}