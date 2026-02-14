package au.com.riviana.rivianaserver.api.web.dtoModels;

import java.util.UUID;

public record ChatAuditDto(
    UUID accountId,
    UUID characterId,
    String characterName,
    String message,
    String channel,
    String scene,
    long sentAtUnix,

    UUID targetCharacterId,
    UUID targetAccountId,
    String targetCharacterName
) {}

