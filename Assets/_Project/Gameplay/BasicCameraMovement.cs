using UnityEngine;
using UnityEngine.InputSystem;

namespace _Project.Gameplay
{
  /// <summary>
  /// Basic free-fly camera movement using the new Unity Input System
  /// </summary>
  public class BasicCameraMovement : MonoBehaviour
  {
    [Header("Movement")]
    public float acceleration = 50f;
    public float accSprintMultiplier = 4f;
    public float dampingCoefficient = 5f;

    [Header("Look")]
    public float lookSensitivity = 0.1f;

    [Header("Cursor")]
    public bool focusOnEnable = true;

    private Vector3 _velocity;

    public Transform planet;


    public float minPitch = -85f;
    public float maxPitch = 85f;

    float yaw;
    float pitch;

    Vector3 previousUp;
    Vector3 tangentForward;
    bool initialized = false;


    static bool Focused
    {
      get => Cursor.lockState == CursorLockMode.Locked;
      set
      {
        Cursor.lockState = value
            ? CursorLockMode.Locked
            : CursorLockMode.None;

        Cursor.visible = !value;
      }
    }

    void OnEnable()
    {
      if (focusOnEnable)
        Focused = true;
    }

    void OnDisable()
    {
      Focused = false;
    }

    void Update()
    {
      // Focus handling
      if (Focused)
        UpdateInput();
      else if (Mouse.current.leftButton.wasPressedThisFrame)
        Focused = true;

      _velocity *= Mathf.Exp(-dampingCoefficient * Time.deltaTime);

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

      pitch = Mathf.Clamp(pitch, minPitch, maxPitch);

      Quaternion surfaceRotation = Quaternion.LookRotation(tangentForward, up);
      Quaternion playerLook =
          Quaternion.AngleAxis(yaw, Vector3.up) *
          Quaternion.AngleAxis(pitch, Vector3.right);

      transform.position += _velocity * Time.deltaTime;
      transform.rotation = surfaceRotation * playerLook;
    }

    void UpdateInput()
    {
      _velocity += GetAccelerationVector() * Time.deltaTime;

      // Mouse look
      Vector2 mouseDelta = Mouse.current.delta.ReadValue();

      pitch -= mouseDelta.y * lookSensitivity;
      yaw += mouseDelta.x * lookSensitivity;

      // Unlock cursor
      if (Keyboard.current.escapeKey.wasPressedThisFrame)
        Focused = false;
    }

    Vector3 GetAccelerationVector()
    {
      Vector3 moveInput = Vector3.zero;

      Keyboard kb = Keyboard.current;

      if (kb.wKey.isPressed)
        moveInput += Vector3.forward;

      if (kb.sKey.isPressed)
        moveInput += Vector3.back;

      if (kb.aKey.isPressed)
        moveInput += Vector3.left;

      if (kb.dKey.isPressed)
        moveInput += Vector3.right;

      if (kb.eKey.isPressed)
        moveInput += Vector3.up;

      if (kb.qKey.isPressed)
        moveInput += Vector3.down;


      Vector3 up = (transform.position - planet.position).normalized;

      Quaternion surfaceRotation = Quaternion.LookRotation(tangentForward, up);

      Quaternion playerLook =
          Quaternion.AngleAxis(yaw, Vector3.up);



      Vector3 direction =
          surfaceRotation * playerLook * moveInput.normalized;

      float currentAcceleration = acceleration;

      if (kb.leftShiftKey.isPressed)
        currentAcceleration *= accSprintMultiplier;

      return direction * currentAcceleration;
    }
  }
}
