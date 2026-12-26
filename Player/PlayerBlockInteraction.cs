using Godot;
using System;

/// <summary>
/// Shared camera-ray block targeting for interactions and debug inspection.
/// Resolves custom model footprints from their registered block dimensions,
/// including models whose upper portion extends into an otherwise-air voxel.
/// </summary>
public static class BlockTargetResolver
{
    public static bool TryGetBlockAlongRay(
        Camera3D camera,
        RayCast3D blockingRay,
        float maxDistance,
        out Vector3I blockPosition,
        out BlockState block,
        out BlockResource resource,
        out Vector3 hitPoint)
    {
        blockPosition = Vector3I.Zero;
        block = BlockState.Air;
        resource = null;
        hitPoint = Vector3.Zero;

        ChunkManager chunks = ChunkManager.Instance;
        if (camera == null || chunks == null ||
            !GodotObject.IsInstanceValid(chunks) ||
            maxDistance <= 0.01f)
            return false;

        Vector3 origin = blockingRay != null ? blockingRay.GlobalPosition : camera.GlobalPosition;
        Vector3 direction = blockingRay != null
            ? (blockingRay.ToGlobal(blockingRay.TargetPosition) - origin).Normalized()
            : -camera.GlobalTransform.Basis.Z.Normalized();
        if (direction.LengthSquared() <= 0.001f)
            return false;

        float blockerDistance = float.PositiveInfinity;
        if (blockingRay != null && blockingRay.IsColliding())
        {
            Vector3 hit = blockingRay.GetCollisionPoint();
            blockerDistance = Mathf.Max(0f, (hit - origin).Dot(direction));
            Vector3 inside = hit - blockingRay.GetCollisionNormal() * 0.002f;
            Vector3I cell = new(
                Mathf.FloorToInt(inside.X),
                Mathf.FloorToInt(inside.Y),
                Mathf.FloorToInt(inside.Z));
            BlockState state = chunks.GetBlockAtWorld(cell);
            if (!state.IsAir())
            {
                blockPosition = cell;
                block = state;
                resource = BlockRegistry.Instance?.GetBlock(state.BlockId);
                hitPoint = hit;
                return true;
            }
        }

        // Sample the ray finely enough to avoid skipping narrow custom models.
        const float step = 0.025f;
        for (float distance = step; distance <= maxDistance; distance += step)
        {
            if (distance > blockerDistance + 0.025f)
                break;

            Vector3 sample = origin + direction * distance;
            Vector3I cell = new(
                Mathf.FloorToInt(sample.X),
                Mathf.FloorToInt(sample.Y),
                Mathf.FloorToInt(sample.Z));

            // A two-block-tall model is stored at its bottom voxel; inspect
            // the cell beneath an upper-half sample as well as nearby cells.
            for (int yOffset = -2; yOffset <= 0; yOffset++)
            for (int xOffset = -1; xOffset <= 1; xOffset++)
            for (int zOffset = -1; zOffset <= 1; zOffset++)
            {
                Vector3I candidate = cell + new Vector3I(xOffset, yOffset, zOffset);
                BlockState candidateBlock = chunks.GetBlockAtWorld(candidate);
                if (candidateBlock.IsAir())
                    continue;

                BlockResource candidateResource =
                    BlockRegistry.Instance?.GetBlock(candidateBlock.BlockId);
                Vector3 size = candidateResource != null && candidateResource.IsCustomShape
                    ? candidateResource.CustomShapeSize
                    : Vector3.One;

                float minX = candidateResource != null && candidateResource.IsCustomShape
                    ? (1f - size.X) * 0.5f : 0f;
                float maxX = minX + size.X;
                float minZ = candidateResource != null && candidateResource.IsCustomShape
                    ? (1f - size.Z) * 0.5f : 0f;
                float maxZ = minZ + size.Z;

                float localX = sample.X - candidate.X;
                float localY = sample.Y - candidate.Y;
                float localZ = sample.Z - candidate.Z;

                if (localX < minX - 0.001f || localX > maxX + 0.001f ||
                    localY < -0.001f || localY > size.Y + 0.001f ||
                    localZ < minZ - 0.001f || localZ > maxZ + 0.001f)
                    continue;

                blockPosition = candidate;
                block = candidateBlock;
                resource = candidateResource;
                hitPoint = sample;
                return true;
            }
        }

        return false;
    }
}

public partial class PlayerBlockInteraction : Node
{
    public override void _Ready() { }
}
