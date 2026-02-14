package au.com.riviana.rivianaserver.api.web.dtoModels;

import java.util.UUID;

public record AccountIgnoreSourceDto(
    UUID sourceCharacterId,
    String sourceCharacterName,
    UUID ignoredAccountId
) {}
