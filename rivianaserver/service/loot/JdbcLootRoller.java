package au.com.riviana.rivianaserver.service.loot;

import lombok.RequiredArgsConstructor;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.stereotype.Service;

import java.math.BigDecimal;
import java.security.SecureRandom;
import java.util.ArrayList;
import java.util.List;
import java.util.Random;
import java.util.UUID;

import lombok.extern.slf4j.Slf4j;

@Slf4j
@Service
@RequiredArgsConstructor
public class JdbcLootRoller implements LootRoller {

  private final JdbcTemplate jdbc;
  private final Random rng = new SecureRandom();

  private record LootRule(
      int minDrops,
      int maxDrops,
      BigDecimal noDropChance,
      Long currencyItemId,
      long currencyMin,
      long currencyMax
  ) {}

  private record LootEntry(long itemId, int weight, long minQty, long maxQty) {}

  @Override
  public List<RolledLootItem> roll(String enemyId, int enemyLevel, UUID ownerCharacterId) {

    Long lootTableId = jdbc.queryForObject("""
        SELECT elt.loot_table_id
        FROM game_ref.enemy_loot_table elt
        WHERE elt.enemy_id = ?
        """, Long.class, enemyId);

    if (lootTableId == null) return List.of();

    LootRule rule = jdbc.queryForObject("""
        SELECT
          ltr.min_drops,
          ltr.max_drops,
          ltr.no_drop_chance,
          ltr.currency_item_id,
          ltr.currency_min,
          ltr.currency_max
        FROM game_ref.loot_table_rules ltr
        WHERE ltr.loot_table_id = ?
        """, (rs, n) -> new LootRule(
        rs.getInt("min_drops"),
        rs.getInt("max_drops"),
        rs.getBigDecimal("no_drop_chance"),
        rs.getObject("currency_item_id") == null ? null : ((Number) rs.getObject("currency_item_id")).longValue(),
        rs.getLong("currency_min"),
        rs.getLong("currency_max")
    ), lootTableId);

    // no-drop roll (still allow currency auto-drop)
    boolean noDrop = rng.nextDouble() < clamp01(rule.noDropChance()).doubleValue();

    List<RolledLootItem> out = new ArrayList<>();

    // currency auto-drop
    if (rule.currencyItemId != null) {
      long amt = rollRange(rule.currencyMin, rule.currencyMax);
      if (amt > 0) out.add(new RolledLootItem(rule.currencyItemId, amt));
    }

    if (noDrop) {
      log.info("[LootRoller] - early return - no drop");
      return out;
    }

    int min = Math.max(0, rule.minDrops);
    int max = Math.max(min, rule.maxDrops);
    int rolls = (max == min) ? min : (rng.nextInt((max - min) + 1) + min);

    if (rolls <= 0) {
      log.info("[LootRoller] - early return - no rolls");
      return out;
    }

    List<LootEntry> entries = jdbc.query("""
        SELECT
          lte.item_id,
          lte.weight,
          lte.min_qty,
          lte.max_qty
        FROM game_ref.loot_table_entries lte
        WHERE lte.loot_table_id = ?
          AND lte.is_enabled = 1
          AND (lte.min_level IS NULL OR lte.min_level <= ?)
          AND (lte.max_level IS NULL OR lte.max_level >= ?)
        """, (rs, n) -> new LootEntry(
        rs.getLong("item_id"),
        rs.getInt("weight"),
        rs.getLong("min_qty"),
        rs.getLong("max_qty")
    ), lootTableId, enemyLevel, enemyLevel);

    log.info("[LootRoller] enemyId={} enemyLevel={} lootTableId={} entriesCount={} noDrop={} currencyAmt={}",
      enemyId, enemyLevel, lootTableId,
      (entries == null ? -1 : entries.size()),
      noDrop,
      (rule.currencyItemId == null ? null : "rolled"));

    if (entries == null || entries.isEmpty()) {
      log.info("[LootRoller] - early return - no entries");
      return out;
    }

    for (int i = 0; i < rolls; i++) {
      LootEntry pick = weightedPick(entries);
      long qty = rollRange(pick.minQty, pick.maxQty);
      if (qty <= 0) continue;
      out.add(new RolledLootItem(pick.itemId, qty));
    }



    return out;
  }

  private LootEntry weightedPick(List<LootEntry> entries) {
    long total = 0;
    for (LootEntry e : entries) total += Math.max(0, e.weight);
    if (total <= 0) return entries.get(0);

    long r = (long) (rng.nextDouble() * total);
    long acc = 0;
    for (LootEntry e : entries) {
      acc += Math.max(0, e.weight);
      if (r < acc) return e;
    }
    return entries.get(entries.size() - 1);
  }

  private long rollRange(long min, long max) {
    long lo = Math.min(min, max);
    long hi = Math.max(min, max);
    if (hi == lo) return lo;
    long span = (hi - lo) + 1;
    long add = (long) Math.floor(rng.nextDouble() * span);
    return lo + add;
  }

  private static BigDecimal clamp01(BigDecimal v) {
    if (v == null) return BigDecimal.ZERO;
    if (v.compareTo(BigDecimal.ZERO) < 0) return BigDecimal.ZERO;
    if (v.compareTo(BigDecimal.ONE) > 0) return BigDecimal.ONE;
    return v;
  }
}
