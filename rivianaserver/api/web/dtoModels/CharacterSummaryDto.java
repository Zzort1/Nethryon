package au.com.riviana.rivianaserver.api.web.dtoModels;

import java.util.UUID;

public record CharacterSummaryDto(UUID characterId, String name, int level, int xp, String scene ) {}