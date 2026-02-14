package au.com.riviana.rivianaserver.api.web.Controller;

import au.com.riviana.rivianaserver.api.txn.repository.CharacterRepository;
import au.com.riviana.rivianaserver.api.web.dtoModels.WorldDropDtos.*;
import au.com.riviana.rivianaserver.service.loot.WorldDropService;
import jakarta.transaction.Transactional;
import lombok.RequiredArgsConstructor;
import lombok.extern.slf4j.Slf4j;
import org.springframework.http.HttpStatus;
import org.springframework.security.access.prepost.PreAuthorize;
import org.springframework.security.core.Authentication;
import org.springframework.web.bind.annotation.*;
import org.springframework.web.server.ResponseStatusException;

import java.util.List;
import java.util.UUID;

@Slf4j
@RestController
@RequestMapping("/world")
@RequiredArgsConstructor
public class WorldDropController {

  private final WorldDropService drops;
  private final CharacterRepository characters;

  /** Server/SERVICE-only: spawn drops on enemy death. */
  @PostMapping("/{worldId}/drops/spawn")
  @PreAuthorize("hasAnyRole('SERVICE','SERVER')")
  @Transactional
  public SpawnWorldDropsResponse spawn(
      @PathVariable String worldId,
      @RequestBody SpawnWorldDropsRequest req) {

    UUID owner = UUID.fromString(req.ownerCharacterId());
    var created = drops.spawnEnemyDrops(
        worldId,
        req.enemyId(),
        req.enemyInstanceId(),
        req.enemyLevel(),
        owner,
        req.x(), req.y(), req.z()
    );
    return new SpawnWorldDropsResponse(created);
  }

  /** Client: list nearby drops for this character. */
  @GetMapping("/{worldId}/drops")
  @Transactional(Transactional.TxType.SUPPORTS)
  public List<WorldDropDto> list(
      @PathVariable String worldId,
      @RequestParam UUID characterId,
      @RequestParam float x,
      @RequestParam float y,
      @RequestParam float z,
      @RequestParam(defaultValue = "18") float radius,
      Authentication auth) {

    assertOwnerOrServer(characterId, auth);
    return drops.listDropsInRange(worldId, characterId, x, y, z, radius);
  }

  /** Client: loot a drop pile. */
  @PostMapping("/drops/{dropId}/loot")
  @ResponseStatus(HttpStatus.NO_CONTENT)
  @Transactional
  public void loot(
      @PathVariable UUID dropId,
      @RequestBody LootWorldDropRequest req,
      Authentication auth) {

    // ---- request visibility ----
    log.info("[WorldDropController] loot() START dropId={} req.characterId={} authPresent={}",
        dropId, safe(req != null ? req.characterId() : null), auth != null);

    if (auth != null) {
      log.info("[WorldDropController] auth principal='{}' authorities={}",
          String.valueOf(auth.getPrincipal()),
          auth.getAuthorities().stream().map(a -> a.getAuthority()).toList());
    }

    UUID characterId;
    try {
      characterId = UUID.fromString(req.characterId());
    } catch (Exception e) {
      log.warn("[WorldDropController] loot() BAD characterId='{}' (cannot parse UUID)", safe(req.characterId()));
      throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "Invalid characterId");
    }

    assertOwnerOrServer(characterId, auth);

    log.info("[WorldDropController] loot() AUTHZ OK -> calling drops.lootDrop(dropId={}, characterId={})",
        dropId, characterId);

    drops.lootDrop(dropId, characterId);

    log.info("[WorldDropController] loot() END dropId={} characterId={}", dropId, characterId);
  }

  // ===================== Authz helper =====================

  private void assertOwnerOrServer(UUID characterId, Authentication auth) {
    if (auth == null) {
      log.warn("[WorldDropController] assertOwnerOrServer FAILED: auth is null (characterId={})", characterId);
      throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, "Unauthorized");
    }

    if (isServiceRequest(auth)) {
      log.info("[WorldDropController] assertOwnerOrServer OK: service/server request (characterId={})", characterId);
      return;
    }

    UUID accId;
    try {
      accId = UUID.fromString(String.valueOf(auth.getPrincipal()));
    } catch (Exception e) {
      log.warn("[WorldDropController] assertOwnerOrServer FAILED: principal not UUID. principal='{}'",
          String.valueOf(auth.getPrincipal()));
      throw new ResponseStatusException(HttpStatus.UNAUTHORIZED, "Unauthorized");
    }

    boolean owns = characters.existsByCharacterIdAndAccountId(characterId, accId);
    // log.info("[WorldDropController] assertOwnerOrServer ownership check: characterId={} accountId={} owns={}",
    //     characterId, accId, owns);

    if (!owns)
      throw new ResponseStatusException(HttpStatus.FORBIDDEN, "Forbidden");
  }

  private boolean isServiceRequest(Authentication auth) {
    return auth.getAuthorities().stream().anyMatch(a -> {
      String v = a.getAuthority();
      return "ROLE_SERVICE".equals(v) || "ROLE_SERVER".equals(v);
    });
  }

  private static String safe(String s) {
    return s == null ? "null" : s;
  }
}
