package au.com.riviana.rivianaserver.api.web.Controller;

import au.com.riviana.rivianaserver.api.web.dtoModels.ref.RefItemDto;
import au.com.riviana.rivianaserver.service.ItemRefService;
import jakarta.transaction.Transactional;
import lombok.RequiredArgsConstructor;
import org.springframework.http.HttpStatus;
import org.springframework.web.bind.annotation.*;
import org.springframework.web.server.ResponseStatusException;

import java.util.List;

/**
 * Read-only reference data APIs for items (game_ref schema).
 *
 * These are safe to expose to players because they contain no player state.
 */
@RestController
@RequestMapping("/ref/items")
@RequiredArgsConstructor
public class ItemRefController {

  private final ItemRefService items;

  @GetMapping("/{itemId}")
  @Transactional(Transactional.TxType.SUPPORTS)
  public RefItemDto get(@PathVariable long itemId) {
    try {
      return items.getById(itemId);
    } catch (IllegalArgumentException e) {
      throw new ResponseStatusException(HttpStatus.NOT_FOUND, e.getMessage());
    }
  }

  @GetMapping("/by-code/{itemCode}")
  @Transactional(Transactional.TxType.SUPPORTS)
  public RefItemDto byCode(@PathVariable String itemCode) {
    try {
      return items.getByCode(itemCode);
    } catch (IllegalArgumentException e) {
      throw new ResponseStatusException(HttpStatus.NOT_FOUND, e.getMessage());
    }
  }

  @GetMapping("/search")
  @Transactional(Transactional.TxType.SUPPORTS)
  public List<RefItemDto> search(
      @RequestParam(name = "q", required = false) String q,
      @RequestParam(name = "typeId", required = false) Integer typeId,
      @RequestParam(name = "rarityId", required = false) Integer rarityId,
      @RequestParam(name = "limit", required = false, defaultValue = "50") int limit) {
    return items.search(q, typeId, rarityId, limit);
  }
}
