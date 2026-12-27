using UnityEngine;
using UnityEngine.AI;

public class BillBoard : MonoBehaviour
{
    [SerializeField] private bool lookAtCamera = true;

    // For 3D bodies: run facing where you're going and turn to the player up close. Without it, an enemy cutting
    // the player off slides sideways while staring at them.
    [SerializeField] private bool faceTravelDirection = false;
    [SerializeField] private float facePlayerRange = 4f;
    [SerializeField] private float turnSpeed = 720f;   // degrees a second
    private NavMeshAgent agent;

    void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
    }

    void Update()
    {
        if (lookAtCamera && Camera.main != null)
        {
            Vector3 targetPos = Camera.main.transform.position;
            targetPos.y = transform.position.y;

            if (faceTravelDirection)
            {
                TurnTowards(targetPos - transform.position);
                return;
            }

            transform.LookAt(targetPos);
        }
    }

    private void TurnTowards(Vector3 toPlayer)
    {
        Vector3 direction = toPlayer;
        if (agent != null && toPlayer.magnitude > facePlayerRange)
        {
            Vector3 travel = agent.velocity;
            travel.y = 0f;
            if (travel.sqrMagnitude > 1f) direction = travel;
        }

        if (direction.sqrMagnitude < 0.0001f) return;
        transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(direction), turnSpeed * Time.deltaTime);
    }

    public void EnableLookAt()
    {
        lookAtCamera = true;
    }

    public void DisableLookAt()
    {
        lookAtCamera = false;
    }
}
