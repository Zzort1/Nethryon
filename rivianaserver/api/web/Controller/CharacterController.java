package au.com.riviana.rivianaserver.api.web.Controller;

import au.com.riviana.rivianaserver.api.txn.repository.CharacterRepository;
import au.com.riviana.rivianaserver.api.txn.repository.LevelCurveRepository;
import au.com.riviana.rivianaserver.api.web.NotFoundException;
import au.com.riviana.rivianaserver.api.web.dtoModels.CharacterSummaryDto;
import au.com.riviana.rivianaserver.api.web.dtoModels.CreateCharacterRequest;
import au.com.riviana.rivianaserver.api.web.dtoModels.EffectiveStatsDto;
import au.com.riviana.rivianaserver.api.web.dtoModels.PoseDto;
import au.com.riviana.rivianaserver.api.web.dtoModels.ProgressViewDto;
import au.com.riviana.rivianaserver.api.web.dtoModels.characterStats.CharacterSnapshotDto;
import au.com.riviana.rivianaserver.service.CharacterService;
import au.com.riviana.rivianaserver.service.ProgressService;
import au.com.riviana.rivianaserver.service.SnapshotService;
import jakarta.transaction.Transactional;
import lombok.RequiredArgsConstructor;
import org.springframework.http.HttpStatus;
import org.springframework.http.ResponseEntity;
import org.springframework.security.access.prepost.PreAuthorize;
import org.springframework.security.core.Authentication;
import org.springframework.web.bind.annotation.*;
import org.springframework.web.server.ResponseStatusException;

import java.util.UUID;

@RestController
@RequestMapping("/characters")
@RequiredArgsConstructor
public class CharacterController {

  private final CharacterRepository characters;
  private final CharacterService characterService;
  private final SnapshotService snapshotService;
  private final LevelCurveRepository levels;
  private final ProgressService progress;

  // ===================== Character =====================

  @GetMapping("/{id}")
  @Transactional(Transactional.TxType.SUPPORTS)
  public au.com.riviana.rivianaserver.api.txn.entities.PlayerCharacter get(
      @PathVariable("id") UUID id,
      Authentication auth) {
    assertOwnerOrServer(id, auth);
    return characters.findById(id)
        .orElseThrow(() -> new ResponseStatusException(
            HttpStatus.NOT_FOUND, "character not found: " + id));
  }

  @PostMapping("/{id}/pose")
  @ResponseStatus(HttpStatus.NO_CONTENT)
  @Transactional
  public void updatePose(
      @PathVariable("id") UUID id,
      @RequestBody PoseDto dto,
      Authentication auth) {
    assertOwnerOrServer(id, auth);

    var c = characters.findById(id)
        .orElseThrow(() -> new ResponseStatusException(HttpStatus.NOT_FOUND, "character not found: " + id));

    c.setScene(dto.scene());
    c.setHpCurrent(dto.hpCurrent());
    c.setPosX(dto.posX());
    c.setPosY(dto.posY());
    c.setPosZ(dto.posZ());
    c.setYawDegrees(dto.yawDegrees());
  }

  // ===================== Effective Stats =====================

  @GetMapping("/{id}/effective-stats")
  @Transactional(Transactional.TxType.SUPPORTS)
  public EffectiveStatsDto effectiveStats(@PathVariable UUID id, Authentication auth) {
    assertOwnerOrServer(id, auth);

    var v = characters.findStats(id);
    if (v == null)
      throw new NotFoundException("character stats");

    var lc = levels.findById(v.level())
        .orElseThrow(() -> new NotFoundException("level curve"));

    int baseHp = lc.getBaseHp();
    var mult = v.hpMult() != null ? v.hpMult() : java.math.BigDecimal.ONE;

    int maxHp = java.math.BigDecimal.valueOf(baseHp)
        .multiply(mult)
        .setScale(0, java.math.RoundingMode.HALF_UP)
        .intValue();
    if (maxHp < 1)
      maxHp = 1;

    int cur = Math.max(0, Math.min(v.hpCurrent(), maxHp));

    return new EffectiveStatsDto(maxHp, cur);
  }

  // ===================== Progress =====================

  @GetMapping("/{id}/progress-view")
  public ProgressViewDto getProgressView(@PathVariable UUID id, Authentication auth) {
    assertOwnerOrServer(id, auth);
    return progress.view(id);
  }

  // Character creation should be PLAYER-only (server token principal name =
  // "SERVER")
  @PostMapping
  @PreAuthorize("!hasRole('SERVER')")
  public ResponseEntity<CharacterSummaryDto> create(
      Authentication auth,
      @RequestBody CreateCharacterRequest req) {
    UUID accountId;
    try {
      accountId = UUID.fromString(auth.getName());
    } catch (Exception e) {
      throw new ResponseStatusException(HttpStatus.FORBIDDEN, "Player auth required");
    }

    var created = characterService.create(accountId, req);
    return ResponseEntity.status(HttpStatus.CREATED).body(created);
  }

  // ===================== Snapshot =====================

  @GetMapping("/{id}/snapshot")
  public CharacterSnapshotDto snapshot(@PathVariable UUID id, Authentication auth) {
    assertOwnerOrServer(id, auth);
    return snapshotService.build(id);
  }

  // ===================== Corpse =====================

  @GetMapping("/{id}/corpse")
  @Transactional(Transactional.TxType.SUPPORTS)
  public ResponseEntity<au.com.riviana.rivianaserver.api.web.dtoModels.CorpseDto> getCorpse(
      @PathVariable UUID id,
      Authentication auth) {
    assertOwnerOrServer(id, auth);

    var c = characters.findById(id)
        .orElseThrow(() -> new ResponseStatusException(HttpStatus.NOT_FOUND, "character not found: " + id));

    if (c.getCorpseScene() == null) {
      return ResponseEntity.noContent().build();
    }

    var dto = new au.com.riviana.rivianaserver.api.web.dtoModels.CorpseDto(
        c.getCorpseScene(),
        c.getCorpsePosX(), c.getCorpsePosY(), c.getCorpsePosZ(),
        c.getCorpseRotX(), c.getCorpseRotY(), c.getCorpseRotZ(), c.getCorpseRotW(),
        c.getCorpsePoseNorm() != null ? c.getCorpsePoseNorm() : 1f);
    return ResponseEntity.ok(dto);
  }

  @PostMapping("/{id}/corpse")
  @ResponseStatus(HttpStatus.NO_CONTENT)
  @Transactional
  public void upsertCorpse(
      @PathVariable UUID id,
      @RequestBody au.com.riviana.rivianaserver.api.web.dtoModels.CorpseDto dto,
      Authentication auth) {
    assertOwnerOrServer(id, auth);

    var c = characters.findById(id)
        .orElseThrow(() -> new ResponseStatusException(HttpStatus.NOT_FOUND, "character not found: " + id));

    c.setCorpseScene(dto.scene());
    c.setCorpsePosX(dto.posX());
    c.setCorpsePosY(dto.posY());
    c.setCorpsePosZ(dto.posZ());
    c.setCorpseRotX(dto.rotX());
    c.setCorpseRotY(dto.rotY());
    c.setCorpseRotZ(dto.rotZ());
    c.setCorpseRotW(dto.rotW());
    c.setCorpsePoseNorm(dto.poseNormalized());
  }

  @DeleteMapping("/{id}/corpse")
  @ResponseStatus(HttpStatus.NO_CONTENT)
  @Transactional
  public void clearCorpse(@PathVariable UUID id, Authentication auth) {
    assertOwnerOrServer(id, auth);

    var c = characters.findById(id)
        .orElseThrow(() -> new ResponseStatusException(HttpStatus.NOT_FOUND, "character not found: " + id));

    c.setCorpseScene(null);
    c.setCorpsePosX(null);
    c.setCorpsePosY(null);
    c.setCorpsePosZ(null);
    c.setCorpseRotX(null);
    c.setCorpseRotY(null);
    c.setCorpseRotZ(null);
    c.setCorpseRotW(null);
    c.setCorpsePoseNorm(null);
  }

  // ===================== Authz helper =====================

  private void assertOwnerOrServer(UUID characterId, Authentication auth) {
    if (auth == null)
      throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, "Unauthorized");

    if (isServiceRequest(auth))
      return;

    UUID accId;
    try {
      accId = UUID.fromString(auth.getName());
    } catch (Exception e) {
      throw new ResponseStatusException(HttpStatus.FORBIDDEN, "Player auth required");
    }

    var c = characters.findById(characterId)
        .orElseThrow(() -> new ResponseStatusException(HttpStatus.NOT_FOUND, "character not found"));

    if (!accId.equals(c.getAccountId())) {
      throw new ResponseStatusException(HttpStatus.FORBIDDEN, "Not your character");
    }
  }

  /** Allow backend calls authenticated via ROLE_SERVICE or ROLE_SERVER */
  private boolean isServiceRequest(Authentication auth) {
    if (auth == null || auth.getAuthorities() == null)
      return false;
    return auth.getAuthorities().stream().anyMatch(a -> {
      var role = a.getAuthority();
      return "ROLE_SERVICE".equals(role) || "ROLE_SERVER".equals(role);
    });
  }
}
