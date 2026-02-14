package au.com.riviana.rivianaserver.service;

import java.util.UUID;
import lombok.RequiredArgsConstructor;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import au.com.riviana.rivianaserver.api.txn.entities.PlayerCharacter;
import au.com.riviana.rivianaserver.api.txn.repository.CharacterRepository;
import au.com.riviana.rivianaserver.api.txn.entities.RefStatsCurve;
import au.com.riviana.rivianaserver.api.txn.entities.XpLevelCurve;
import au.com.riviana.rivianaserver.api.txn.repository.RefStatsCurveRepository;
import au.com.riviana.rivianaserver.api.txn.repository.XpLevelCurveRepository;
import au.com.riviana.rivianaserver.api.web.dtoModels.characterStats.BaseStatsDto;
import au.com.riviana.rivianaserver.api.web.dtoModels.characterStats.CharacterSnapshotDto;
import au.com.riviana.rivianaserver.api.web.dtoModels.characterStats.DefenceDto;
import au.com.riviana.rivianaserver.api.web.dtoModels.characterStats.DerivedTuningDto;
import au.com.riviana.rivianaserver.api.web.dtoModels.characterStats.OffenceDto;

@Service
@RequiredArgsConstructor
public class SnapshotService {
  private final CharacterRepository characters;
  private final RefStatsCurveRepository statsRepo;
  private final XpLevelCurveRepository lvlRepo;

  @Transactional(readOnly = true)
  public CharacterSnapshotDto build(UUID characterId) {
    PlayerCharacter c = characters.findById(characterId)
        .orElseThrow(() -> new IllegalArgumentException("character not found"));

    RefStatsCurve sc = statsRepo.findById(c.getLevel())
        .orElseThrow(() -> new IllegalStateException("missing ref_stats_curve for level " + c.getLevel()));
    XpLevelCurve lc = lvlRepo.findById(c.getLevel())
        .orElseThrow(() -> new IllegalStateException("missing ref_level_curve for level " + c.getLevel()));

    // Base stats (no mult)
    BaseStatsDto base = new BaseStatsDto(sc.getStr(), sc.getAgi(), sc.getIntel(), sc.getVitality());

    // Derived tuning (global per-level)
    DerivedTuningDto derived = new DerivedTuningDto(
        sc.getBaseHpPerVit().doubleValue(),
        sc.getBaseResource(),
        sc.getBaseCritChance().doubleValue(),
        sc.getBaseAttackSpeed().doubleValue()
    );

    // Offence (apply ATK multiplier)
    double atkMul = c.getAtkMult() != null ? c.getAtkMult().doubleValue() : 1.0;
    OffenceDto off = new OffenceDto(
        sc.getRangedPower().doubleValue() * atkMul,
        sc.getSpellPower().doubleValue()  * atkMul,
        sc.getBaseCritChance().doubleValue(), // keep simple; add per-gear later
        sc.getCritDamageMult().doubleValue()
    );

    // Defence (apply DEF multiplier)
    double defMul = c.getDefMult() != null ? c.getDefMult().doubleValue() : 1.0;
    DefenceDto def = new DefenceDto(
        sc.getArmorPct().doubleValue()     * defMul,
        sc.getResiliencePct().doubleValue()* defMul
    );

    // HP
    double hpPerVit = sc.getBaseHpPerVit().doubleValue();
    int baseMax = (int)Math.round(base.vitality() * hpPerVit);
    double hpMul = c.getHpMult() != null ? c.getHpMult().doubleValue() : 1.0;
    int maxHp = (int)Math.max(1, Math.round(baseMax * hpMul));

    int cur = c.getHpCurrent(); // trust DB current; clamp
    int hpCurrent = Math.max(0, Math.min(cur, maxHp));
    if (cur > maxHp) {
      // optional: persist clamp
      c.setHpCurrent(hpCurrent);
    }

    return new CharacterSnapshotDto(
        c.getLevel(),
        c.getXp(),
        lc.getXpToNext(),
        base, derived, off, def,
        maxHp, hpCurrent
    );
  }
}
