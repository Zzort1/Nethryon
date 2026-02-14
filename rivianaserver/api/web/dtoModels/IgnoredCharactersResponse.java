package au.com.riviana.rivianaserver.api.web.dtoModels;

import java.util.List;
import java.util.UUID;

public record IgnoredCharactersResponse(
    List<AccountIgnoreSourceDto> sourceIgnores,
    List<UUID> ignoredCharacterIds
) {}
