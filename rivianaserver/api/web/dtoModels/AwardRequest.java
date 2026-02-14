package au.com.riviana.rivianaserver.api.web.dtoModels;

import jakarta.validation.constraints.Min;

public record AwardRequest(
        @Min(1) int amount,
        @Min(1) int enemyLevel,
        boolean elite) {}