package au.com.riviana.rivianaserver.api.web.dtoModels;

import jakarta.validation.constraints.Min;

/**
 * Mirrors Unity's AwardEventDto. Primarily used for diagnostics/auditing.
 * The backend currently uses the flush snapshot + (sessionId, sequenceTo) for idempotency.
 */
public record AwardEventDto(
        @Min(1) long sequence,
        @Min(0) int baseAmount,
        @Min(1) int enemyLevel,
        boolean elite,
        @Min(0) int awardedXp,
        @Min(0) long awardedAtUnixMs
) {
}
