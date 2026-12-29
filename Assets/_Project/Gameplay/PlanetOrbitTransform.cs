using UnityEngine;

namespace _Project.Gameplay
{
  public class PlanetOrbitTransform : MonoBehaviour
  {
    public Transform planet;
    public float sensitivity = 2f;
    public float minPitch = -85f;
    public float maxPitch = 85f;

    float yaw;
    float pitch;

    Vector3 previousUp;
    Vector3 tangentForward;
    bool initialized;

    void LateUpdate()
    {
      if (planet == null) return;

      Vector3 up = (transform.position - planet.position).normalized;

      if (!initialized)
      {
        tangentForward = Vector3.ProjectOnPlane(transform.forward, up).normalized;

        if (tangentForward.sqrMagnitude < 0.001f)
          tangentForward = Vector3.ProjectOnPlane(planet.forward, up).normalized;

        previousUp = up;
        initialized = true;
      }
      else
      {
        Quaternion surfaceTurn = Quaternion.FromToRotation(previousUp, up);
        tangentForward = surfaceTurn * tangentForward;
        tangentForward = Vector3.ProjectOnPlane(tangentForward, up).normalized;
        previousUp = up;
      }

      yaw += Input.GetAxis("Mouse X") * sensitivity;
      pitch -= Input.GetAxis("Mouse Y") * sensitivity;
      pitch = Mathf.Clamp(pitch, minPitch, maxPitch);

      Quaternion surfaceRotation = Quaternion.LookRotation(tangentForward, up);
      Quaternion playerLook =
          Quaternion.AngleAxis(yaw, Vector3.up) *
          Quaternion.AngleAxis(pitch, Vector3.right);

      transform.rotation = surfaceRotation * playerLook;
    }
  }
}
