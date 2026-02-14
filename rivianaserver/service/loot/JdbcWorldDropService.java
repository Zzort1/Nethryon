package au.com.riviana.rivianaserver.service.loot;

import au.com.riviana.rivianaserver.api.web.dtoModels.WorldDropDtos.WorldDropDto;
import au.com.riviana.rivianaserver.api.web.dtoModels.WorldDropDtos.WorldDropItemDto;
import au.com.riviana.rivianaserver.service.InventoryService;
import lombok.RequiredArgsConstructor;

import org.springframework.dao.EmptyResultDataAccessException;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import java.security.SecureRandom;
import java.time.Duration;
import java.util.*;

import au.com.riviana.rivianaserver.service.WalletService;

import lombok.extern.slf4j.Slf4j;

@Slf4j
@Service
@RequiredArgsConstructor
public class JdbcWorldDropService implements WorldDropService {

  private final JdbcTemplate jdbc;
  private final LootRoller lootRoller;
  private final InventoryService inventoryService;

  private final WalletService walletService;

  private final Random rng = new SecureRandom();

  private static final Duration DEFAULT_TTL = Duration.ofMinutes(8);

  @Override
  @Transactional
  public List<WorldDropDto> spawnEnemyDrops(
      String worldId,
      String enemyId,
      String enemyInstanceId,
      int enemyLevel,
      UUID ownerCharacterId,
      float x,
      float y,
      float z) {


    log.info("[WorldDropService] spawnEnemyDrops enemyId={} enemyLevel={} ownerCharacterId={}", enemyId, enemyLevel, ownerCharacterId);

    List<LootRoller.RolledLootItem> rolled = lootRoller.roll(enemyId, enemyLevel, ownerCharacterId);
    if (rolled == null || rolled.isEmpty())
      return List.of();

    int reserveSeconds = resolveReserveSeconds(enemyId);

    // Diablo-ish scatter: one pile per rolled item.
    List<WorldDropDto> created = new ArrayList<>(rolled.size());
    for (LootRoller.RolledLootItem it : rolled) {
      UUID dropId = UUID.randomUUID();

      float[] p = scatter(x, y, z);
      float px = p[0], py = p[1], pz = p[2];

      jdbc.update("""
          INSERT INTO game_txn.world_drop
            (drop_id, world_id, x, y, z,
             spawned_utc,
             expires_utc,
             owner_character_id, owner_expires_utc,
             source_enemy_id, source_enemy_instance_id,
             state)
          VALUES
            (UUID_TO_BIN(?), ?, ?, ?, ?,
             NOW(3),
             DATE_ADD(NOW(3), INTERVAL ? SECOND),
             ?,
             CASE WHEN ? > 0 THEN DATE_ADD(NOW(3), INTERVAL ? SECOND) ELSE NULL END,
             ?, ?,
             'ACTIVE')
          """,
          dropId.toString(),
          worldId, px, py, pz,
          (int) DEFAULT_TTL.toSeconds(),
          ownerCharacterId.toString(),
          reserveSeconds, reserveSeconds,
          enemyId, enemyInstanceId);

      jdbc.update("""
          INSERT INTO game_txn.world_drop_items
            (drop_id, item_id, instance_id, quantity)
          VALUES
            (UUID_TO_BIN(?), ?, NULL, ?)
          """, dropId.toString(), it.itemId(), it.quantity());

      created.add(loadDropDto(dropId));
    }

    return created;
  }

  @Override
  @Transactional(readOnly = true)
  public List<WorldDropDto> listDropsInRange(String worldId, UUID ownerCharacterId, float x, float y, float z,
      float radius) {
    float r2 = radius * radius;

    List<String> dropIds = jdbc.query("""
        SELECT BIN_TO_UUID(drop_id) AS drop_id
        FROM game_txn.world_drop
        WHERE world_id = ?
          AND state = 'ACTIVE'
          AND owner_character_id = ?
          AND (expires_utc IS NULL OR expires_utc > NOW(3))
          AND ((x-?)*(x-?) + (y-?)*(y-?) + (z-?)*(z-?)) <= ?
        ORDER BY spawned_utc DESC
        LIMIT 200
        """, (rs, n) -> rs.getString("drop_id"),
        worldId,
        ownerCharacterId.toString(),
        x, x, y, y, z, z, r2);

    if (dropIds == null || dropIds.isEmpty())
      return List.of();

    List<WorldDropDto> out = new ArrayList<>(dropIds.size());
    for (String id : dropIds)
      out.add(loadDropDto(UUID.fromString(id)));
    return out;
  }

  @Transactional
  public void lootDrop(UUID dropId, UUID characterId) {

    final String dropIdStr = dropId.toString();
    final String characterIdStr = characterId.toString();

    log.info("[WorldDropService] lootDrop START dropId={} characterId={}", dropIdStr, characterIdStr);

    // Sanity: can DB convert UUID_TO_BIN/BIN_TO_UUID consistently for this UUID?
    // (If this returns null, UUID_TO_BIN isn't matching your stored format.)
    try {
      String dbEcho = jdbc.queryForObject("""
          SELECT BIN_TO_UUID(UUID_TO_BIN(?)) AS echo
          """, String.class, dropIdStr);
      log.info("[WorldDropService] uuid/binary echo: input={} echo={}", dropIdStr, dbEcho);
    } catch (Exception e) {
      log.warn("[WorldDropService] uuid/binary echo FAILED for dropId={} msg={}", dropIdStr, e.getMessage());
    }

    DropLockRow drop = null;
    try {
      drop = jdbc.queryForObject("""
          SELECT
            state,
            owner_character_id
          FROM game_txn.world_drop
          WHERE drop_id = UUID_TO_BIN(?)
          FOR UPDATE
          """, (rs, n) -> new DropLockRow(
          rs.getString("state"),
          rs.getString("owner_character_id")), dropIdStr);
    } catch (EmptyResultDataAccessException e) {
      log.warn("[WorldDropService] world_drop NOT FOUND (after UUID_TO_BIN) dropId={}", dropIdStr);
    }

    if (drop == null) {
      log.info("[WorldDropService] lootDrop END (no-op): drop row null. dropId={}", dropIdStr);
      return;
    }

    log.info("[WorldDropService] world_drop found: dropId={} state='{}' owner_character_id(raw)='{}'",
        dropIdStr, drop.state, drop.ownerCharacterId);

    // Optional: show BIN_TO_UUID(drop_id) and BIN_TO_UUID(owner_character_id) for
    // readability
    try {
      Object[] readable = jdbc.queryForObject("""
          SELECT
            BIN_TO_UUID(drop_id) AS drop_id,
            CASE WHEN owner_character_id IS NULL THEN NULL ELSE BIN_TO_UUID(owner_character_id) END AS owner_uuid,
            state
          FROM game_txn.world_drop
          WHERE drop_id = UUID_TO_BIN(?)
          """, (rs, n) -> new Object[] {
          rs.getString("drop_id"),
          rs.getString("owner_uuid"),
          rs.getString("state")
      }, dropIdStr);
      log.info("[WorldDropService] world_drop readable: drop_id={} owner_uuid={} state={}",
          readable[0], readable[1], readable[2]);
    } catch (Exception e) {
      log.debug("[WorldDropService] readable select skipped/failed: {}", e.getMessage());
    }

    if (!"ACTIVE".equalsIgnoreCase(drop.state)) {
      log.info("[WorldDropService] lootDrop END (no-op): state not ACTIVE. state='{}' dropId={}", drop.state,
          dropIdStr);
      return;
    }

    // Per-player loot enforcement
    if (drop.ownerCharacterId != null && !drop.ownerCharacterId.equals(characterIdStr)) {
      log.warn("[WorldDropService] lootDrop DENIED: not your loot. owner_character_id='{}' requester='{}' dropId={}",
          drop.ownerCharacterId, characterIdStr, dropIdStr);
      throw new IllegalStateException("Not your loot");
    }

    final int ITEM_TYPE_CURRENCY = 9;

    List<LootedDropItem> items = jdbc.query("""
        SELECT
          wdi.item_id,
          wdi.quantity,
          i.item_type_id
        FROM game_txn.world_drop_items wdi
        JOIN game_ref.items i ON i.item_id = wdi.item_id
        WHERE wdi.drop_id = UUID_TO_BIN(?)
        FOR UPDATE
        """, (rs, n) -> new LootedDropItem(
        rs.getLong("item_id"),
        rs.getLong("quantity"),
        rs.getInt("item_type_id")), dropIdStr);

    int itemCount = (items == null) ? 0 : items.size();
    log.info("[WorldDropService] world_drop_items locked rows count={} for dropId={}", itemCount, dropIdStr);

    if (items != null) {
      for (LootedDropItem it : items) {

        if (it.itemTypeId() == ITEM_TYPE_CURRENCY) {
          log.info("[WorldDropService] wallet.add CALL characterId={} currencyItemId={} amount={} dropId={}",
              characterIdStr, it.itemId(), it.quantity(), dropIdStr);

          walletService.add(
              characterId,
              it.itemId(),
              it.quantity(),
              "LOOT_WORLD_DROP",
              dropIdStr);

          log.info("[WorldDropService] wallet.add DONE characterId={} currencyItemId={} amount={} dropId={}",
              characterIdStr, it.itemId(), it.quantity(), dropIdStr);

        } else {
          log.info("[WorldDropService] inventory.addLoot CALL characterId={} itemId={} qty={} dropId={} typeId={}",
              characterIdStr, it.itemId(), it.quantity(), dropIdStr, it.itemTypeId());

          inventoryService.addLoot(characterId, it.itemId(), it.quantity());

          log.info("[WorldDropService] inventory.addLoot DONE characterId={} itemId={} qty={} dropId={} typeId={}",
              characterIdStr, it.itemId(), it.quantity(), dropIdStr, it.itemTypeId());
        }
      }
    }

    int del = jdbc.update("""
        DELETE FROM game_txn.world_drop_items
        WHERE drop_id = UUID_TO_BIN(?)
        """, dropIdStr);
    log.info("[WorldDropService] world_drop_items DELETE affectedRows={} dropId={}", del, dropIdStr);

    int upd = jdbc.update("""
        UPDATE game_txn.world_drop
        SET state='LOOTED',
            looted_by_character_id = ?,
            looted_utc = NOW(3),
            version = version + 1
        WHERE drop_id = UUID_TO_BIN(?)
        """, characterIdStr, dropIdStr);
    log.info("[WorldDropService] world_drop UPDATE(LOOTED) affectedRows={} dropId={} lootedBy={}", upd, dropIdStr,
        characterIdStr);

    log.info("[WorldDropService] lootDrop END dropId={} characterId={}", dropIdStr, characterIdStr);
  }

  // ------------------------ helpers ------------------------
  private record DropLockRow(String state, String ownerCharacterId) {
  }

  private record LootedDropItem(long itemId, long quantity, int itemTypeId) {
  }

  private WorldDropDto loadDropDto(UUID dropId) {
    Object[] d = jdbc.queryForObject("""
        SELECT
          BIN_TO_UUID(d.drop_id) AS drop_id,
          d.world_id,
          d.x, d.y, d.z,
          d.state,
          d.owner_character_id
        FROM game_txn.world_drop d
        WHERE d.drop_id = UUID_TO_BIN(?)
        """, (rs, n) -> new Object[] {
        rs.getString("drop_id"),
        rs.getString("world_id"),
        rs.getFloat("x"),
        rs.getFloat("y"),
        rs.getFloat("z"),
        rs.getString("state"),
        rs.getString("owner_character_id")
    }, dropId.toString());

    if (d == null) {
      return new WorldDropDto(dropId.toString(), null, 0, 0, 0, "UNKNOWN", null, List.of());
    }

    List<WorldDropItemDto> items = jdbc.query("""
        SELECT
          wdi.item_id,
          wdi.quantity,
          i.name,
          i.icon_address,
          i.prefab_address,
          i.rarity_id
        FROM game_txn.world_drop_items wdi
        JOIN game_ref.items i ON i.item_id = wdi.item_id
        WHERE wdi.drop_id = UUID_TO_BIN(?)
        ORDER BY wdi.drop_item_id ASC
        """, (rs, n) -> new WorldDropItemDto(
        rs.getLong("item_id"),
        rs.getLong("quantity"),
        rs.getString("name"),
        rs.getString("icon_address"),
        rs.getString("prefab_address"),
        rs.getInt("rarity_id")), dropId.toString());

    return new WorldDropDto(
        (String) d[0],
        (String) d[1],
        (Float) d[2],
        (Float) d[3],
        (Float) d[4],
        (String) d[5],
        (String) d[6],
        items == null ? List.of() : items);
  }

  private int resolveReserveSeconds(String enemyId) {
    Integer sec = jdbc.queryForObject("""
        SELECT ltr.reserve_seconds
        FROM game_ref.enemy_loot_table elt
        JOIN game_ref.loot_table_rules ltr ON ltr.loot_table_id = elt.loot_table_id
        WHERE elt.enemy_id = ?
        """, Integer.class, enemyId);
    return sec == null ? 0 : Math.max(0, sec);
  }

  private float[] scatter(float x, float y, float z) {
    double angle = rng.nextDouble() * (Math.PI * 2.0);
    double radius = 0.35 + rng.nextDouble() * 0.95; // 0.35..1.30
    float dx = (float) (Math.cos(angle) * radius);
    float dz = (float) (Math.sin(angle) * radius);
    return new float[] { x + dx, y, z + dz };
  }
}
