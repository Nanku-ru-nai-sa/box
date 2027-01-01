using Godot;

public partial class Mob
{
    private float _perkWebSlowTimer;
    private float _perkWebDamageTimer;
    private float _perkWebDamagePerSecond;

    public void ApplyPerkWebSlow(float durationSeconds, float damagePerSecond)
    {
        _perkWebSlowTimer = Mathf.Max(_perkWebSlowTimer, durationSeconds);
        _perkWebDamagePerSecond = Mathf.Max(_perkWebDamagePerSecond, damagePerSecond);
        _perkWebDamageTimer = 0f;
    }

    private void UpdatePerkWebSlow(float delta)
    {
        if (_perkWebSlowTimer <= 0f)
        {
            _perkWebDamagePerSecond = 0f;
            _perkWebDamageTimer = 0f;
            return;
        }

        _perkWebSlowTimer = Mathf.Max(0f, _perkWebSlowTimer - delta);
        _perkWebDamageTimer += delta;

        while (_perkWebDamageTimer >= 0.5f && Health > 0f)
        {
            _perkWebDamageTimer -= 0.5f;
            TakeDamage(_perkWebDamagePerSecond * 0.5f);
        }
    }

    private float GetPerkWebMovementMultiplier() =>
        _perkWebSlowTimer > 0f ? 0.5f : 1f;
}
