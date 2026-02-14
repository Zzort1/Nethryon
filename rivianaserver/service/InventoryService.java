package au.com.riviana.rivianaserver.service;

import au.com.riviana.rivianaserver.api.web.dtoModels.InventoryItemDto;
import au.com.riviana.rivianaserver.api.web.dtoModels.InventoryPageDto;
import lombok.RequiredArgsConstructor;
import lombok.extern.slf4j.Slf4j;

import org.springframework.dao.DataAccessException;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import java.sql.ResultSet;
import java.sql.SQLException;
import java.util.ArrayList;
import java.util.List;
import java.util.UUID;

@Slf4j
@Service
@RequiredArgsConstructor
public class InventoryService {

  private final JdbcTemplate jdbc;

  /** Ensure inventory meta rows exist for BAG_MAIN and EQUIPPED (idempotent). */
  // @Transactional
  //public void ensureInventoryMeta(UUID characterId) {
    // String id = characterId.toString();

    // Ensure containers exist (safe even if you already created them)
    // jdbc.update("""
    // INSERT INTO game_txn.containers (container_id, code, display_name)
    // VALUES (1,'BAG_MAIN','Main Bag')
    // ON DUPLICATE KEY UPDATE display_name = VALUES(display_name)
    // """);
    // jdbc.update("""
    // INSERT INTO game_txn.containers (container_id, code, display_name)
    // VALUES (2,'EQUIPPED','Equipped')
    // ON DUPLICATE KEY UPDATE display_name = VALUES(display_name)
    // """);

    // // Seed meta rows
    // jdbc.update("""
    // INSERT INTO game_txn.character_inventory_meta (character_id, container_id,
    // next_free_position)
    // VALUES (?, 1, 0)
    // ON DUPLICATE KEY UPDATE next_free_position = next_free_position
    // """, id);
    // jdbc.update("""
    // INSERT INTO game_txn.character_inventory_meta (character_id, container_id,
    // next_free_position)
    // VALUES (?, 2, 1)
    // ON DUPLICATE KEY UPDATE next_free_position = next_free_position
    // """, id);
 // }

  public int resolveContainerId(String containerCode) {
    if (containerCode == null || containerCode.isBlank())
      return 1;
    return switch (containerCode.trim().toUpperCase()) {
      case "BAG_MAIN", "BAG" -> 1;
      case "EQUIPPED", "EQUIP" -> 2;
      default -> throw new IllegalArgumentException("Unknown containerCode: " + containerCode);
    };
  }

  public String resolveContainerCode(int containerId) {
    return switch (containerId) {
      case 1 -> "BAG_MAIN";
      case 2 -> "EQUIPPED";
      default -> "UNKNOWN";
    };
  }

  // ===================== Reads =====================

  @Transactional(readOnly = true)
  public InventoryPageDto getPage(UUID characterId, String containerCode, Long afterPositionId, int limit) {
    // ensureInventoryMeta(characterId);
    int safeLimit = Math.max(1, Math.min(limit, 500));
    int containerId = resolveContainerId(containerCode);
    long after = (afterPositionId == null ? -1 : afterPositionId);

    List<InventoryItemDto> rows = jdbc.query("""
        SELECT
          ci.position_id,
          ci.item_id,
          ci.instance_id,
          ci.quantity,

          i.name,
          i.description,
          i.icon_address,
          i.prefab_address,
          i.rarity_id,
          i.item_type_id,
          i.item_subtype_id,
          i.equip_slot_id,
          i.is_stackable,
          i.max_stack_size,
          i.is_consumable,
          i.bind_type,
          i.level_req,
          i.item_level
        FROM game_txn.character_inventory ci
        JOIN game_ref.items i ON i.item_id = ci.item_id
        WHERE ci.character_id = ?
          AND ci.container_id = ?
          AND ci.position_id > ?
        ORDER BY ci.position_id ASC
        LIMIT ?
        """, (rs, rowNum) -> mapInventoryItem(rs), characterId.toString(), containerId, after, safeLimit);

    Long next = rows.isEmpty() ? null : rows.get(rows.size() - 1).positionId();

    return new InventoryPageDto(resolveContainerCode(containerId), safeLimit, afterPositionId, next, rows);
  }

  @Transactional(readOnly = true)
  public List<InventoryItemDto> getEquipped(UUID characterId) {
    // ensureInventoryMeta(characterId);
    int containerId = 2;

    return jdbc.query("""
        SELECT
          ci.position_id,
          ci.item_id,
          ci.instance_id,
          ci.quantity,

          i.name,
          i.description,
          i.icon_address,
          i.prefab_address,
          i.rarity_id,
          i.item_type_id,
          i.item_subtype_id,
          i.equip_slot_id,
          i.is_stackable,
          i.max_stack_size,
          i.is_consumable,
          i.bind_type,
          i.level_req,
          i.item_level
        FROM game_txn.character_inventory ci
        JOIN game_ref.items i ON i.item_id = ci.item_id
        WHERE ci.character_id = ?
          AND ci.container_id = ?
        ORDER BY ci.position_id ASC
        """, (rs, rowNum) -> mapInventoryItem(rs), characterId.toString(), containerId);
  }

  // ===================== Mutations =====================

  /**
   * Add items to BAG_MAIN, stacking where possible, otherwise creating new slots.
   * Server/SERVICE-only endpoint should call this.
   */

  @Transactional
  public void addLoot(UUID characterId, long itemId, long amount) {
    log.info("[InventoryService] addLoot START characterId={} itemId={} amount={}",
        characterId, itemId, amount);

    if (amount <= 0)
      throw new IllegalArgumentException("amount must be > 0");

    // meta no longer required
    String charId = characterId.toString();
    int containerId = 1;

    RefItemStacking stacking = getStackingRules(itemId);
    log.info("[InventoryService] stacking rules itemId={} stackable={} maxStackSize={}",
        itemId, stacking.stackable, stacking.maxStackSize);

    long remaining = amount;

    if (stacking.stackable) {
      long before = remaining;
      remaining = fillExistingStacks(charId, containerId, itemId, remaining, stacking.maxStackSize);
      log.info("[InventoryService] fillExistingStacks itemId={} before={} afterRemaining={}",
          itemId, before, remaining);
    }

    while (remaining > 0) {
      long toPut = stacking.stackable ? Math.min(remaining, stacking.maxStackSize) : 1;

      long pos = allocateFirstOpenPosition(charId, containerId);

      log.info("[InventoryService] inserting slot characterId={} containerId={} positionId={} itemId={} qty={}",
          charId, containerId, pos, itemId, toPut);

      int ins = jdbc.update("""
          INSERT INTO game_txn.character_inventory
            (character_id, container_id, position_id, item_id, instance_id, quantity)
          VALUES
            (?, ?, ?, ?, NULL, ?)
          """, charId, containerId, pos, itemId, toPut);

      log.info("[InventoryService] insert affectedRows={} characterId={} positionId={}", ins, charId, pos);

      remaining -= toPut;
    }

    log.info("[InventoryService] addLoot END characterId={} itemId={} amount={}", characterId, itemId, amount);
  }

  /**
   * Move/swaps two positions inside the same container (or between BAG_MAIN and
   * EQUIPPED if you want).
   */
  @Transactional
  public void move(UUID characterId, String containerCode, long fromPositionId, long toPositionId) {
    if (fromPositionId == toPositionId)
      return;
    // ensureInventoryMeta(characterId);

    String charId = characterId.toString();
    int containerId = resolveContainerId(containerCode);

    // Lock any involved rows for deterministic swap
    var from = getSlotForUpdate(charId, containerId, fromPositionId);
    var to = getSlotForUpdate(charId, containerId, toPositionId);

    if (from == null)
      throw new IllegalArgumentException("fromPositionId is empty");

    if (to == null) {
      // move into empty slot
      jdbc.update("""
          UPDATE game_txn.character_inventory
          SET position_id = ?, version = version + 1
          WHERE character_id = ? AND container_id = ? AND position_id = ?
          """, toPositionId, charId, containerId, fromPositionId);
      return;
    }

    // swap using a temp sentinel position (very large) to avoid PK conflict
    long sentinel = 9223372036854770000L - (fromPositionId % 1000);

    jdbc.update("""
        UPDATE game_txn.character_inventory
        SET position_id = ?, version = version + 1
        WHERE character_id = ? AND container_id = ? AND position_id = ?
        """, sentinel, charId, containerId, fromPositionId);

    jdbc.update("""
        UPDATE game_txn.character_inventory
        SET position_id = ?, version = version + 1
        WHERE character_id = ? AND container_id = ? AND position_id = ?
        """, fromPositionId, charId, containerId, toPositionId);

    jdbc.update("""
        UPDATE game_txn.character_inventory
        SET position_id = ?, version = version + 1
        WHERE character_id = ? AND container_id = ? AND position_id = ?
        """, toPositionId, charId, containerId, sentinel);
  }

  /** Split a stack into a new empty slot. */
  @Transactional
  public void split(UUID characterId, String containerCode, long fromPositionId, long toPositionId, long amount) {
    if (amount <= 0)
      throw new IllegalArgumentException("amount must be > 0");
    if (fromPositionId == toPositionId)
      throw new IllegalArgumentException("fromPositionId must differ");

    // ensureInventoryMeta(characterId);

    String charId = characterId.toString();
    int containerId = resolveContainerId(containerCode);

    var from = getSlotForUpdate(charId, containerId, fromPositionId);
    if (from == null)
      throw new IllegalArgumentException("fromPositionId is empty");

    // ensure destination empty
    var to = getSlotForUpdate(charId, containerId, toPositionId);
    if (to != null)
      throw new IllegalArgumentException("toPositionId already occupied");

    if (from.quantity < amount)
      throw new IllegalArgumentException("not enough quantity to split");

    // reduce original
    long newQty = from.quantity - amount;
    if (newQty == 0)
      throw new IllegalArgumentException("split would empty original; use move instead");

    jdbc.update("""
        UPDATE game_txn.character_inventory
        SET quantity = ?, version = version + 1
        WHERE character_id = ? AND container_id = ? AND position_id = ?
        """, newQty, charId, containerId, fromPositionId);

    // insert new stack
    jdbc.update("""
        INSERT INTO game_txn.character_inventory
          (character_id, container_id, position_id, item_id, instance_id, quantity)
        VALUES
          (?, ?, ?, ?, ?, ?)
        """, charId, containerId, toPositionId, from.itemId, from.instanceId, amount);
  }

  /**
   * Consume/removes items from a slot. Deletes the row when quantity reaches 0.
   */
  @Transactional
  public void consume(UUID characterId, String containerCode, long positionId, long amount) {
    if (amount <= 0)
      throw new IllegalArgumentException("amount must be > 0");
    // ensureInventoryMeta(characterId);

    String charId = characterId.toString();
    int containerId = resolveContainerId(containerCode);

    var slot = getSlotForUpdate(charId, containerId, positionId);
    if (slot == null)
      throw new IllegalArgumentException("slot is empty");

    if (slot.quantity < amount)
      throw new IllegalArgumentException("not enough quantity");

    long remaining = slot.quantity - amount;
    if (remaining == 0) {
      jdbc.update("""
          DELETE FROM game_txn.character_inventory
          WHERE character_id = ? AND container_id = ? AND position_id = ?
          """, charId, containerId, positionId);
    } else {
      jdbc.update("""
          UPDATE game_txn.character_inventory
          SET quantity = ?, version = version + 1
          WHERE character_id = ? AND container_id = ? AND position_id = ?
          """, remaining, charId, containerId, positionId);
    }
  }

  // ===================== internal helpers =====================

  private InventoryItemDto mapInventoryItem(ResultSet rs) throws SQLException {
    return new InventoryItemDto(
        rs.getLong("position_id"),
        rs.getLong("item_id"),
        (Long) rs.getObject("instance_id"),
        rs.getLong("quantity"),
        rs.getString("name"),
        rs.getString("description"),
        rs.getString("icon_address"),
        rs.getString("prefab_address"),
        rs.getInt("rarity_id"),
        rs.getInt("item_type_id"),
        (Integer) rs.getObject("item_subtype_id"),
        (Integer) rs.getObject("equip_slot_id"),
        rs.getBoolean("is_stackable"),
        rs.getInt("max_stack_size"),
        rs.getBoolean("is_consumable"),
        rs.getString("bind_type"),
        rs.getInt("level_req"),
        rs.getInt("item_level"));
  }

  private record SlotRow(long positionId, long itemId, Long instanceId, long quantity) {
  }

  private SlotRow getSlotForUpdate(String charId, int containerId, long positionId) {
    List<SlotRow> r = jdbc.query("""
        SELECT position_id, item_id, instance_id, quantity
        FROM game_txn.character_inventory
        WHERE character_id = ? AND container_id = ? AND position_id = ?
        FOR UPDATE
        """, (rs, rowNum) -> new SlotRow(
        rs.getLong("position_id"),
        rs.getLong("item_id"),
        (Long) rs.getObject("instance_id"),
        rs.getLong("quantity")), charId, containerId, positionId);
    return r.isEmpty() ? null : r.get(0);
  }

  private record RefItemStacking(boolean stackable, int maxStackSize) {
  }

  private RefItemStacking getStackingRules(long itemId) {
    try {
      return jdbc.queryForObject("""
          SELECT is_stackable, max_stack_size
          FROM game_ref.items
          WHERE item_id = ?
          """, (rs, rowNum) -> new RefItemStacking(rs.getBoolean("is_stackable"), rs.getInt("max_stack_size")), itemId);
    } catch (DataAccessException e) {
      throw new IllegalArgumentException("Unknown item_id: " + itemId);
    }
  }

  /**
   * Fill existing stacks for item, maximizing existing slots before creating new
   * ones.
   * Caller should already hold a transaction and (ideally) meta row lock.
   */
  private long fillExistingStacks(String charId, int containerId, long itemId, long remaining, int maxStack) {
    if (remaining <= 0)
      return 0;

    // Find candidate stacks with room (lock them)
    List<SlotRow> candidates = jdbc.query("""
        SELECT position_id, item_id, instance_id, quantity
        FROM game_txn.character_inventory
        WHERE character_id = ?
          AND container_id = ?
          AND item_id = ?
          AND instance_id IS NULL
          AND quantity < ?
        ORDER BY position_id ASC
        FOR UPDATE
        """, (rs, rowNum) -> new SlotRow(
        rs.getLong("position_id"),
        rs.getLong("item_id"),
        (Long) rs.getObject("instance_id"),
        rs.getLong("quantity")), charId, containerId, itemId, maxStack);

    for (SlotRow s : candidates) {
      if (remaining <= 0)
        break;
      long room = maxStack - s.quantity;
      if (room <= 0)
        continue;

      long add = Math.min(remaining, room);
      jdbc.update("""
          UPDATE game_txn.character_inventory
          SET quantity = quantity + ?, version = version + 1
          WHERE character_id = ? AND container_id = ? AND position_id = ?
          """, add, charId, containerId, s.positionId);

      remaining -= add;
    }

    return remaining;
  }

  /**
 * Allocate the first open position_id in the container (starting at 0),
 * otherwise append at MAX(position_id)+1.
 *
 * Runs inside the caller's @Transactional context.
 *
 * Concurrency note:
 * - With a UNIQUE constraint on (character_id, container_id, position_id),
 *   concurrent inserts can't double-claim a slot.
 * - If you don't have that constraint, you can still race.
 */
private long allocateFirstOpenPosition(String charId, int containerId) {

      
  // Fast path: if slot 0 is empty, take it.
  Integer slot0 = jdbc.query("""
      SELECT 1
      FROM game_txn.character_inventory
      WHERE character_id = ? AND container_id = ? AND position_id = 0
      LIMIT 1
      """, rs -> rs.next() ? 1 : null, charId, containerId);

  if (slot0 == null) return 0L;

  // Find the first "gap" (hole) by looking for a position whose next position doesn't exist.
  // Example positions: 0,1,2,4 -> row at 2 has no 3 -> returns 3
  Long firstHole = jdbc.queryForObject("""
      SELECT MIN(ci.position_id + 1) AS first_hole
      FROM game_txn.character_inventory ci
      LEFT JOIN game_txn.character_inventory ci2
        ON ci2.character_id = ci.character_id
       AND ci2.container_id = ci.container_id
       AND ci2.position_id = ci.position_id + 1
      WHERE ci.character_id = ?
        AND ci.container_id = ?
        AND ci2.position_id IS NULL
      """, Long.class, charId, containerId);

  // If we found a hole AND that hole isn't occupied, use it.
  // (The join logic should already ensure it's missing, but this makes it robust.)
  if (firstHole != null) {
    Integer exists = jdbc.query("""
        SELECT 1
        FROM game_txn.character_inventory
        WHERE character_id = ? AND container_id = ? AND position_id = ?
        LIMIT 1
        """, rs -> rs.next() ? 1 : null, charId, containerId, firstHole);

    if (exists == null) return firstHole;
  }

  // Otherwise append at end: MAX + 1 (or 0 if empty)
  Long maxPos = jdbc.queryForObject("""
      SELECT MAX(position_id)
      FROM game_txn.character_inventory
      WHERE character_id = ? AND container_id = ?
      """, Long.class, charId, containerId);

  return (maxPos == null) ? 0L : (maxPos + 1L);
}
}
