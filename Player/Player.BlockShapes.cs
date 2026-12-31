using Godot;
using System;

public partial class Player
{
    private bool TryPlaceChiseledShape(string blockId, ChunkManager chunks, bool consume)
    {
        bool isSlab = IsSlabShapeId(blockId);
        bool isSteps = IsStepsShapeId(blockId);
        if (!isSlab && !isSteps)
            return false;

        if (chunks == null || _rayCast == null || !_rayCast.IsColliding())
            return true;

        Vector3 normal = _rayCast.GetCollisionNormal();
        Vector3 hitPoint = _rayCast.GetCollisionPoint();
        if (isSlab)
        {
            Vector3 insideHit = hitPoint - normal * 0.001f;
            Vector3I hitCell = new(
                Mathf.FloorToInt(insideHit.X),
                Mathf.FloorToInt(insideHit.Y),
                Mathf.FloorToInt(insideHit.Z));
            BlockState existingSlab = chunks.GetBlockAtWorld(hitCell);
            // Complete a matching half slab along whichever axis it occupies.
            // The second slab must be placed against the exposed split face.
            bool completesSlab = existingSlab.BlockId == blockId && IsSlabShapeId(existingSlab.BlockId) &&
                (
                    (existingSlab.BitMask == 0x0F && normal.Y > 0.5f) ||
                    (existingSlab.BitMask == 0xF0 && normal.Y < -0.5f) ||
                    (existingSlab.BitMask == 0x55 && normal.X > 0.5f) ||
                    (existingSlab.BitMask == 0xAA && normal.X < -0.5f) ||
                    (existingSlab.BitMask == 0x33 && normal.Z > 0.5f) ||
                    (existingSlab.BitMask == 0xCC && normal.Z < -0.5f)
                );
            if (completesSlab)
            {
                existingSlab.BitMask = 0xFF;
                chunks.SetBlockAtWorld(hitCell, existingSlab);
                _worldStats?.RecordBlockPlaced();
                GrantExperience(1);
                if (consume)
                    _inventory.RemoveItem(_selectedBlockId, 1);
                return true;
            }
        }
        Vector3 worldTarget = hitPoint + normal * 0.5f;
        Vector3I cell = new(
            Mathf.FloorToInt(worldTarget.X),
            Mathf.FloorToInt(worldTarget.Y),
            Mathf.FloorToInt(worldTarget.Z));

        if (!chunks.GetBlockAtWorld(cell).IsAir() || IsActorOccupyingBlockCell(cell))
            return true;

        Vector3 localHit = _rayCast.GetCollisionPoint() - new Vector3(cell.X, cell.Y, cell.Z);
        byte mask;
        byte rotation = 0;

        if (blockId == "slab")
        {
            // The 2x2x2 mask lets a slab occupy either half of the block
            // along whichever axis the player clicks.
            if (Mathf.Abs(normal.Y) >= Mathf.Abs(normal.X) &&
                Mathf.Abs(normal.Y) >= Mathf.Abs(normal.Z))
                mask = localHit.Y >= 0.5f ? (byte)0xF0 : (byte)0x0F;
            else if (Mathf.Abs(normal.X) >= Mathf.Abs(normal.Z))
                mask = localHit.X >= 0.5f ? (byte)0xAA : (byte)0x55;
            else
                mask = localHit.Z >= 0.5f ? (byte)0xCC : (byte)0x33;
        }
        else
        {
            // Standard stair profile: a full lower half plus the rear
            // half of the upper tier. Rotate the voxel mask to face the
            // player's horizontal look direction.
            Vector3 forward = -GlobalTransform.Basis.Z;
            forward.Y = 0f;
            forward = forward.LengthSquared() > 0.0001f ? forward.Normalized() : Vector3.Forward;
            rotation = Mathf.Abs(forward.X) > Mathf.Abs(forward.Z)
                ? (forward.X > 0f ? (byte)1 : (byte)3)
                : (forward.Z > 0f ? (byte)2 : (byte)0);

            rotation = (byte)((rotation + 2) % 4);
            bool upsideDown = localHit.Y >= 0.5f;
            byte baseMask = upsideDown ? (byte)0xFC : (byte)0xCF;
            mask = RotateStairMask(baseMask, rotation);
        }

        chunks.SetBlockAtWorld(cell, new BlockState
        {
            BlockId = blockId,
            BitMask = mask,
            Rotation = rotation,
            Features = Array.Empty<string>()
        });

        _worldStats?.RecordBlockPlaced();
        GrantExperience(1);
        if (consume)
            _inventory.RemoveItem(_selectedBlockId, 1);
        return true;
    }

    private static bool IsSlabShapeId(string blockId)
    {
        return blockId == "slab" ||
               (!string.IsNullOrEmpty(blockId) &&
                blockId.EndsWith("_slab", StringComparison.Ordinal));
    }

    private static bool IsStepsShapeId(string blockId)
    {
        return blockId is "steps" or "stairs" ||
               (!string.IsNullOrEmpty(blockId) &&
                blockId.EndsWith("_steps", StringComparison.Ordinal));
    }

    private static byte RotateStairMask(byte mask, byte quarterTurns)
    {
        byte result = 0;
        for (int bit = 0; bit < 8; bit++)
        {
            if ((mask & (1 << bit)) == 0)
                continue;

            int x = bit & 1;
            int y = (bit >> 2) & 1;
            int z = (bit >> 1) & 1;
            for (int turn = 0; turn < quarterTurns; turn++)
            {
                int nextX = 1 - z;
                int nextZ = x;
                x = nextX;
                z = nextZ;
            }
            int rotatedBit = x + z * 2 + y * 4;
            result |= (byte)(1 << rotatedBit);
        }
        return result;
    }
}
