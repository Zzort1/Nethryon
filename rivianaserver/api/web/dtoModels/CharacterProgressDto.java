package au.com.riviana.rivianaserver.api.web.dtoModels;

import jakarta.validation.constraints.Min;

public record CharacterProgressDto(
        @Min(1) int level,
        @Min(0) int xp) {
}