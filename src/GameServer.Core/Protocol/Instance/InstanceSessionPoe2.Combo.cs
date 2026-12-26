namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private const double ComboSeconds = 6;

    // The count lives in each skill record's ComboCurrentStat; this keeps its 6 s window.
    private readonly Dictionary<uint, double> _comboExpires = [];
    private readonly HashSet<uint> _comboChanges = [];

    private static int ComboStat(GrantedSkillPoe2 skill, uint key) =>
        skill.SkillStats?.FirstOrDefault(s => s.Key == key).Value ?? 0;

    private int ComboCount(GrantedSkillPoe2 skill, double now) =>
        ComboStat(skill, InstanceGemsPoe2.ComboRequiredStat) > 0 && now < _comboExpires.GetValueOrDefault(skill.Id, 0)
            ? ComboStat(skill, InstanceGemsPoe2.ComboCurrentStat) : 0;

    private bool WaitingForCombo(GrantedSkillPoe2 skill, double now)
    {
        int required = ComboStat(skill, InstanceGemsPoe2.ComboRequiredStat);
        return required > 0 && ComboCount(skill, now) < required;
    }

    private void SetCombo(GrantedSkillPoe2 skill, int count)
    {
        if (ComboStat(skill, InstanceGemsPoe2.ComboCurrentStat) == count) return;
        var updated = skill with { SkillStats = [.. skill.SkillStats!.Select(s =>
            s.Key == InstanceGemsPoe2.ComboCurrentStat ? (s.Key, count) : s)] };
        _player = _player with { Skills = [.. (_player.Skills ?? []).Select(s => s.Id == skill.Id ? updated : s)] };
        _comboChanges.Add(skill.Id);
    }

    // A damaging strike of another skill builds each finisher that can use the active weapon; an accepted use
    // spends the finisher's own counter. The counter expires after six seconds without a gain.
    private void UpdateCombo(uint source, bool consume, double now)
    {
        if (_player.Skills is not { } skills) return;
        foreach (var skill in skills)
        {
            if ((skill.Id == source) != consume) continue;
            int required = ComboStat(skill, InstanceGemsPoe2.ComboRequiredStat);
            if (required <= 0) continue;
            if (consume)
            {
                SetCombo(skill, 0);
                _comboExpires.Remove(skill.Id);
                continue;
            }
            if (WeaponRefused(skill.Id)) continue;
            int next = Math.Min(required, ComboCount(skill, now) + 1);
            _comboExpires[skill.Id] = now + ComboSeconds;
            SetCombo(skill, next);
        }
    }

    private void ResetCombo()
    {
        foreach (var skill in _player.Skills ?? [])
            if (ComboStat(skill, InstanceGemsPoe2.ComboRequiredStat) > 0)
            {
                SetCombo(skill, 0);
                _comboExpires.Remove(skill.Id);
            }
    }

    private void ResetComboSlot(byte slot)
    {
        uint id = InstanceGemsPoe2.FirstGemSkillId + slot;
        if (_player.Skills?.FirstOrDefault(s => s.Id == id) is { } skill) SetCombo(skill, 0);
        _comboExpires.Remove(id);
    }

    // The target, ground and held paths all check the same gate before mana or an action echo.
    // The counter is spent after the attack passes its own gate (BeginSkillAttack or UseRegistered), not here:
    // spending it first made that inner check refuse the use it had just paid for.
    private bool PayAttack(uint id, double now, out byte[][] sent)
    {
        var skill = _player.Skills?.FirstOrDefault(s => s.Id == id);
        if (skill is not null && WaitingForCombo(skill, now)) { sent = []; return false; }
        return SpendMana(id, out sent);
    }
}
