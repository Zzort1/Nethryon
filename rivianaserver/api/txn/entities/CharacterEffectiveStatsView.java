package au.com.riviana.rivianaserver.api.txn.entities;

import java.math.BigDecimal;
import java.util.UUID;

public record CharacterEffectiveStatsView(
    UUID characterId,
    int level,
    int xp,
    BigDecimal hpMult,
    BigDecimal atkMult,
    BigDecimal defMult,
    int hpCurrent
) {}