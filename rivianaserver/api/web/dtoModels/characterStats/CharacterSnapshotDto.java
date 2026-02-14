package au.com.riviana.rivianaserver.api.web.dtoModels.characterStats;

public record CharacterSnapshotDto(
    int level,
    int xp,
    int xpToNext,
    BaseStatsDto baseStats,
    DerivedTuningDto derived,
    OffenceDto offence,
    DefenceDto defence,
    int maxHp,
    int hpCurrent
) {}
