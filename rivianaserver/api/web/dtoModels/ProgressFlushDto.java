package au.com.riviana.rivianaserver.api.web.dtoModels;

import jakarta.validation.Valid;
import jakarta.validation.constraints.Min;
import jakarta.validation.constraints.NotBlank;

/**
 * Batched, session-based progress snapshot used by the Unity dedicated server.
 *
 * Idempotency is provided by (sessionId, sequenceTo):
 * - duplicates / retries with the same sessionId and sequenceTo are ignored.
 * - a new sessionId always wins (e.g. reconnect/restart).
 */
public record ProgressFlushDto(
        @NotBlank String sessionId,
        @Min(0) long sequenceFrom,
        @Min(0) long sequenceTo,
        @Min(1) int level,
        @Min(0) int xp,
        @Min(0) int xpToNext,
        @Min(0) int absoluteXp,
        @Valid AwardEventDto[] awards
) {
}
