package au.com.riviana.rivianaserver.service;

import au.com.riviana.rivianaserver.api.txn.entities.LevelCurve;
import au.com.riviana.rivianaserver.api.txn.repository.CharacterRepository;
import au.com.riviana.rivianaserver.api.txn.repository.LevelCurveRepository;
import au.com.riviana.rivianaserver.api.web.NotFoundException;
import au.com.riviana.rivianaserver.api.web.dtoModels.ProgressFlushDto;
import au.com.riviana.rivianaserver.api.web.dtoModels.ProgressViewDto;
import lombok.RequiredArgsConstructor;

import java.util.UUID;

import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

@RequiredArgsConstructor
@Service
@Transactional
public class ProgressService {

    private final CharacterRepository characters;
    private final LevelCurveRepository levels; // NEW

    @Transactional(readOnly = true)
    public ProgressViewDto view(UUID id) {
        var c = characters.findById(id)
                .orElseThrow(() -> new NotFoundException("character not found: " + id));
        int req = requiredXp(c.getLevel());
        return new ProgressViewDto(c.getLevel(), c.getXp(), req);
    }

    public ProgressViewDto setSnapshot(UUID id, int level, int xp) {
        level = Math.max(1, level);
        xp = Math.max(0, xp);

        int req = requiredXp(level);
        while (xp >= req) {
            xp -= req;
            level++;
            req = requiredXp(level);
        }

        save(id, level, xp);
        return new ProgressViewDto(level, xp, req);
    }

    public ProgressViewDto applyAward(UUID id, int amount, int enemyLevel, boolean elite) {
        var c = characters.findById(id).orElseThrow(() -> new NotFoundException("character not found: " + id));
        int level = Math.max(1, c.getLevel());
        int xp = Math.max(0, c.getXp());

        int delta = computeAward(amount, enemyLevel, elite);
        xp += Math.max(0, delta);

        int req = requiredXp(level);
        while (xp >= req) {
            xp -= req;
            level++;
            req = requiredXp(level);
        }

        c.setLevel(level);
        c.setXp(xp);
        characters.saveAndFlush(c);
        return new ProgressViewDto(level, xp, req);
    }

    /**
     * Apply a buffered flush snapshot sent by the Unity dedicated server.
     *
     * This is idempotent by (sessionId, sequenceTo). Retries/duplicates are ignored.
     */
    public ProgressViewDto applyFlush(UUID id, ProgressFlushDto body) {
        // Normalize to guarantee DB invariants even if client and server curve tables drift slightly.
        ProgressPair norm = normalize(body.level(), body.xp());

        String sessionId = body.sessionId();
        long seq = body.sequenceTo();

        // Conditional bulk update avoids optimistic locking hot-row contention under bursts.
        characters.applyProgressFlush(id, sessionId, seq, norm.level(), norm.xp());

        // Return the authoritative DB state (either the new snapshot or current if duplicate/older).
        var c = characters.findById(id)
                .orElseThrow(() -> new NotFoundException("character not found: " + id));

        int req = requiredXp(Math.max(1, c.getLevel()));
        return new ProgressViewDto(c.getLevel(), c.getXp(), req);
    }

    // ------- helpers -------

    @Transactional(readOnly = true)
    int requiredXp(int level) {
        return levels.findById(level).map(LevelCurve::getXpToNext)
                .orElseThrow(() -> new NotFoundException("missing level curve for level " + level));
    }

    private int absoluteXp(int level, int xp) {
        int sum = 0;
        for (int l = 1; l < level; l++) {
            sum += requiredXp(l);
        }
        return sum + Math.max(0, xp);
    }

    private record ProgressPair(int level, int xp) {
    }

    /** Ensure (level,xp) obeys curve boundaries (xp < xpToNext for given level). */
    private ProgressPair normalize(int level, int xp) {
        level = Math.max(1, level);
        xp = Math.max(0, xp);

        int req = requiredXp(level);
        while (xp >= req) {
            xp -= req;
            level++;
            req = requiredXp(level);
        }
        return new ProgressPair(level, xp);
    }

    private ProgressPair load(UUID id) {
        var c = characters.findById(id)
                .orElseThrow(() -> new NotFoundException("Character not found: " + id));
        return new ProgressPair(c.getLevel(), c.getXp());
    }

    private void save(UUID id, int level, int xp) {
        var c = characters.findById(id)
                .orElseThrow(() -> new NotFoundException("Character not found: " + id));
        c.setLevel(level);
        c.setXp(xp);
        characters.saveAndFlush(c);
    }

    private int computeAward(int base, int enemyLevel, boolean elite) {
        float mult = 1f + 0.05f * Math.max(0, enemyLevel - 1);
        if (elite)
            mult *= 2f;
        return Math.round(base * mult);
    }
}
