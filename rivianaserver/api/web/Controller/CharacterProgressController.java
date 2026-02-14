package au.com.riviana.rivianaserver.api.web.Controller;

import au.com.riviana.rivianaserver.api.web.dtoModels.AwardRequest;
import au.com.riviana.rivianaserver.api.web.dtoModels.CharacterProgressDto;
import au.com.riviana.rivianaserver.api.web.dtoModels.ProgressFlushDto;
import au.com.riviana.rivianaserver.api.web.dtoModels.ProgressViewDto;
import au.com.riviana.rivianaserver.service.ProgressService;
import jakarta.validation.Valid;
import lombok.RequiredArgsConstructor;

import java.util.UUID;

import org.springframework.http.MediaType;
import org.springframework.security.access.prepost.PreAuthorize;
import org.springframework.web.bind.annotation.*;

@RestController
@RequestMapping(value = "/characters", produces = MediaType.APPLICATION_JSON_VALUE)
@RequiredArgsConstructor
public class CharacterProgressController {

    private final ProgressService progressService;

    /** Snapshot updater (level/xp pair). SERVER ONLY. */
    @PreAuthorize("hasRole('SERVER')")
    @PostMapping(path = "/{id}/progress", consumes = MediaType.APPLICATION_JSON_VALUE)
    public ProgressViewDto setSnapshot(@PathVariable UUID id,
                                       @Valid @RequestBody CharacterProgressDto body) {
        return progressService.setSnapshot(id, body.level(), body.xp());
    }

    /** Authoritative award endpoint. SERVER ONLY. */
    @PreAuthorize("hasRole('SERVER')")
    @PostMapping(path = "/{id}/award", consumes = MediaType.APPLICATION_JSON_VALUE)
    public ProgressViewDto awardDirect(@PathVariable UUID id,
                                       @Valid @RequestBody AwardRequest req) {
        return progressService.applyAward(id, req.amount(), req.enemyLevel(), req.elite());
    }

    /** Back-compat: /characters/{id}/progress/award. SERVER ONLY. */
    @PreAuthorize("hasRole('SERVER')")
    @PostMapping(path = "/{id}/progress/award", consumes = MediaType.APPLICATION_JSON_VALUE)
    public ProgressViewDto awardUnderProgress(@PathVariable UUID id,
                                              @Valid @RequestBody AwardRequest req) {
        return progressService.applyAward(id, req.amount(), req.enemyLevel(), req.elite());
    }

    /**
     * Batched snapshot flush (Unity server in-memory buffering). SERVER ONLY.
     * Accepts a deterministic snapshot + award diagnostics and persists idempotently.
     */
    @PreAuthorize("hasRole('SERVER')")
    @PostMapping(path = "/{id}/progress/flush", consumes = MediaType.APPLICATION_JSON_VALUE)
    public ProgressViewDto flush(@PathVariable UUID id,
                                 @Valid @RequestBody ProgressFlushDto body) {
        return progressService.applyFlush(id, body);
    }
}
