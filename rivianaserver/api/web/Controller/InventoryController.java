package au.com.riviana.rivianaserver.api.web.Controller;

import au.com.riviana.rivianaserver.api.txn.repository.CharacterRepository;
import au.com.riviana.rivianaserver.api.web.dtoModels.*;
import au.com.riviana.rivianaserver.service.InventoryService;
import au.com.riviana.rivianaserver.service.WalletService;
import jakarta.transaction.Transactional;
import lombok.RequiredArgsConstructor;
import org.springframework.http.HttpStatus;
import org.springframework.security.access.prepost.PreAuthorize;
import org.springframework.security.core.Authentication;
import org.springframework.web.bind.annotation.*;
import org.springframework.web.server.ResponseStatusException;

import java.util.List;
import java.util.UUID;

@RestController
@RequestMapping("/characters")
@RequiredArgsConstructor
public class InventoryController {

  private final CharacterRepository characters;
  private final InventoryService inventory;
  private final WalletService wallet; // useful for loot packages that include currency

  // ===================== Read inventory =====================

  /**
   * Paginated bag read. Use afterPositionId as a cursor.
   * Example: /characters/{id}/inventory?container=BAG_MAIN&limit=200&afterPositionId=123
   */
  @GetMapping("/{id}/inventory")
  @Transactional(Transactional.TxType.SUPPORTS)
  public InventoryPageDto getInventory(
      @PathVariable("id") UUID characterId,
      @RequestParam(name = "container", required = false) String container,
      @RequestParam(name = "afterPositionId", required = false) Long afterPositionId,
      @RequestParam(name = "limit", required = false, defaultValue = "200") int limit,
      Authentication auth) {
    assertOwnerOrServer(characterId, auth);
    return inventory.getPage(characterId, container, afterPositionId, limit);
  }

  /** Convenience: equipped items (slot id is position_id). */
  @GetMapping("/{id}/equipped")
  @Transactional(Transactional.TxType.SUPPORTS)
  public List<InventoryItemDto> getEquipped(
      @PathVariable("id") UUID characterId,
      Authentication auth) {
    assertOwnerOrServer(characterId, auth);
    return inventory.getEquipped(characterId);
  }

  // ===================== Inventory mutations =====================

  /** Move/swap within a container (bag drag/drop). */
  @PostMapping("/{id}/inventory/move")
  @ResponseStatus(HttpStatus.NO_CONTENT)
  @Transactional
  public void move(
      @PathVariable("id") UUID characterId,
      @RequestBody InventoryMoveRequest req,
      Authentication auth) {
    assertOwnerOrServer(characterId, auth);
    inventory.move(characterId, req.containerCode(), req.fromPositionId(), req.toPositionId());
  }

  /** Split a stack into an empty slot. */
  @PostMapping("/{id}/inventory/split")
  @ResponseStatus(HttpStatus.NO_CONTENT)
  @Transactional
  public void split(
      @PathVariable("id") UUID characterId,
      @RequestBody InventorySplitRequest req,
      Authentication auth) {
    assertOwnerOrServer(characterId, auth);
    inventory.split(characterId, req.containerCode(), req.fromPositionId(), req.toPositionId(), req.amount());
  }

  /** Consume/remove items from a slot. */
  @PostMapping("/{id}/inventory/consume")
  @ResponseStatus(HttpStatus.NO_CONTENT)
  @Transactional
  public void consume(
      @PathVariable("id") UUID characterId,
      @RequestBody InventoryConsumeRequest req,
      Authentication auth) {
    assertOwnerOrServer(characterId, auth);
    inventory.consume(characterId, req.containerCode(), req.positionId(), req.amount());
  }

  /**
   * Server/SERVICE-only loot add. This is what your combat/loot pipeline calls.
   * (You can add a richer "loot package" endpoint later that includes currency + multiple items.)
   */
  @PostMapping("/{id}/inventory/loot")
  @PreAuthorize("hasAnyRole('SERVICE','SERVER')")
  @ResponseStatus(HttpStatus.NO_CONTENT)
  @Transactional
  public void loot(
      @PathVariable("id") UUID characterId,
      @RequestBody InventoryLootRequest req) {

    inventory.addLoot(characterId, req.itemId(), req.amount());

    // Optional: if the loot item is currency, you probably want it to go to wallet instead of bag.
    // You can enforce this in DB/service later. For now, keep the endpoint strictly for non-currency items.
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
