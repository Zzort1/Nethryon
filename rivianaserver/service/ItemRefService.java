package au.com.riviana.rivianaserver.service;

import au.com.riviana.rivianaserver.api.web.dtoModels.ref.RefItemDto;
import lombok.RequiredArgsConstructor;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import java.sql.ResultSet;
import java.sql.SQLException;
import java.util.List;

@Service
@RequiredArgsConstructor
public class ItemRefService {

  private final JdbcTemplate jdbc;

  @Transactional(readOnly = true)
  public RefItemDto getById(long itemId) {
    var rows = jdbc.query(BASE_SELECT + " WHERE i.item_id = ?", (rs, rn) -> map(rs), itemId);
    if (rows.isEmpty())
      throw new IllegalArgumentException("item not found: " + itemId);
    return rows.get(0);
  }

  @Transactional(readOnly = true)
  public RefItemDto getByCode(String itemCode) {
    var rows = jdbc.query(BASE_SELECT + " WHERE i.item_code = ?", (rs, rn) -> map(rs), itemCode);
    if (rows.isEmpty())
      throw new IllegalArgumentException("item not found: " + itemCode);
    return rows.get(0);
  }

  @Transactional(readOnly = true)
  public List<RefItemDto> search(String q, Integer typeId, Integer rarityId, int limit) {
    int safeLimit = Math.max(1, Math.min(limit, 200));
    String query = (q == null ? "" : q.trim());

    StringBuilder sql = new StringBuilder(BASE_SELECT);
    sql.append(" WHERE 1=1 ");
    new Object();

    // Build dynamic filters with parameter list
    java.util.ArrayList<Object> params = new java.util.ArrayList<>();

    if (!query.isEmpty()) {
      sql.append(" AND (i.name LIKE ? OR i.item_code LIKE ?) ");
      params.add("%" + query + "%");
      params.add("%" + query + "%");
    }
    if (typeId != null) {
      sql.append(" AND i.item_type_id = ? ");
      params.add(typeId);
    }
    if (rarityId != null) {
      sql.append(" AND i.rarity_id = ? ");
      params.add(rarityId);
    }

    sql.append(" ORDER BY i.item_level ASC, i.rarity_id ASC, i.item_id ASC LIMIT ? ");
    params.add(safeLimit);

    return jdbc.query(sql.toString(), (rs, rn) -> map(rs), params.toArray());
  }

  // ===================== mapping =====================

  private RefItemDto map(ResultSet rs) throws SQLException {
    // base
    long itemId = rs.getLong("item_id");
    String itemCode = rs.getString("item_code");
    String name = rs.getString("name");
    String description = rs.getString("description");

    int rarityId = rs.getInt("rarity_id");
    int itemTypeId = rs.getInt("item_type_id");
    Integer itemSubtypeId = (Integer) rs.getObject("item_subtype_id");

    Integer equipSlotId = (Integer) rs.getObject("equip_slot_id");
    boolean isStackable = rs.getBoolean("is_stackable");
    int maxStackSize = rs.getInt("max_stack_size");
    boolean isConsumable = rs.getBoolean("is_consumable");
    boolean isTradeable = rs.getBoolean("is_tradeable");
    boolean isSellable = rs.getBoolean("is_sellable");
    String bindType = rs.getString("bind_type");

    int levelReq = rs.getInt("level_req");
    int itemLevel = rs.getInt("item_level");
    long baseValueCopper = rs.getLong("base_value_copper");

    String iconAddress = rs.getString("icon_address");
    String prefabAddress = rs.getString("prefab_address");
    String modelId = rs.getString("model_id");

    boolean enabled = rs.getBoolean("is_enabled");
    long version = rs.getLong("version");

    // extensions (nullable)
    RefItemDto.WeaponExt weapon = null;
    if (rs.getObject("weapon_hand") != null) {
      var rangeBd = rs.getBigDecimal("range_meters");
      Double rangeMeters = (rangeBd == null) ? null : rangeBd.doubleValue();

      weapon = new RefItemDto.WeaponExt(
          rs.getString("weapon_hand"),
          rs.getString("weapon_class"),
          rs.getLong("min_damage"),
          rs.getLong("max_damage"),
          rs.getLong("attack_speed_ms"),
          rangeMeters);
    }

    RefItemDto.ArmourExt armour = null;
    if (rs.getObject("armour_class") != null) {
      armour = new RefItemDto.ArmourExt(
          rs.getString("armour_class"),
          rs.getLong("armour_value"),
          (Integer) rs.getObject("durability_max"));
    }

    RefItemDto.JewelryExt jewelry = null;
    if (rs.getObject("jewelry_class") != null) {
      jewelry = new RefItemDto.JewelryExt(
          rs.getString("jewelry_class"),
          rs.getInt("socket_count"));
    }

    RefItemDto.TrinketExt trinket = null;
    if (rs.getObject("has_active_effect") != null) {
      trinket = new RefItemDto.TrinketExt(
          rs.getBoolean("has_active_effect"),
          (Integer) rs.getObject("cooldown_ms"));
    }

    RefItemDto.CharmExt charm = null;
    if (rs.getObject("charm_class") != null) {
      charm = new RefItemDto.CharmExt(rs.getString("charm_class"));
    }

    RefItemDto.GemExt gem = null;
    if (rs.getObject("gem_color") != null) {
      gem = new RefItemDto.GemExt(rs.getString("gem_color"), rs.getInt("gem_tier"));
    }

    RefItemDto.MaterialExt material = null;
    if (rs.getObject("material_class") != null) {
      material = new RefItemDto.MaterialExt(rs.getString("material_class"));
    }

    RefItemDto.TrashExt trash = null;
    if (rs.getObject("vendor_only") != null) {
      trash = new RefItemDto.TrashExt(rs.getBoolean("vendor_only"));
    }

    RefItemDto.CurrencyExt currency = null;
    if (rs.getObject("currency_code") != null) {
      currency = new RefItemDto.CurrencyExt(rs.getString("currency_code"), rs.getBoolean("is_major_currency"));
    }

    return new RefItemDto(
        itemId, itemCode, name, description,
        rarityId, itemTypeId, itemSubtypeId,
        equipSlotId,
        isStackable, maxStackSize,
        isConsumable, isTradeable, isSellable,
        bindType,
        levelReq, itemLevel,
        baseValueCopper,
        iconAddress, prefabAddress, modelId,
        enabled, version,
        weapon, armour, jewelry, trinket, charm, gem, material, trash, currency);
  }

  private static final String BASE_SELECT = """
      SELECT
        i.item_id,
        i.item_code,
        i.name,
        i.description,

        i.rarity_id,
        i.item_type_id,
        i.item_subtype_id,

        i.equip_slot_id,
        i.is_stackable,
        i.max_stack_size,
        i.is_consumable,
        i.is_tradeable,
        i.is_sellable,
        i.bind_type,

        i.level_req,
        i.item_level,
        i.base_value_copper,

        i.icon_address,
        i.prefab_address,
        i.model_id,

        i.is_enabled,
        i.version,

        w.weapon_hand,
        w.weapon_class,
        w.min_damage,
        w.max_damage,
        w.attack_speed_ms,
        w.range_meters,

        a.armour_class,
        a.armour_value,
        a.durability_max,

        j.jewelry_class,
        j.socket_count,

        t.has_active_effect,
        t.cooldown_ms,

        ch.charm_class,

        g.gem_color,
        g.gem_tier,

        m.material_class,

        tr.vendor_only,

        c.currency_code,
        c.is_major_currency
      FROM game_ref.items i
      LEFT JOIN game_ref.item_weapon w   ON w.item_id = i.item_id
      LEFT JOIN game_ref.item_armour a   ON a.item_id = i.item_id
      LEFT JOIN game_ref.item_jewelry j  ON j.item_id = i.item_id
      LEFT JOIN game_ref.item_trinket t  ON t.item_id = i.item_id
      LEFT JOIN game_ref.item_charm ch   ON ch.item_id = i.item_id
      LEFT JOIN game_ref.item_gem g      ON g.item_id = i.item_id
      LEFT JOIN game_ref.item_material m ON m.item_id = i.item_id
      LEFT JOIN game_ref.item_trash tr   ON tr.item_id = i.item_id
      LEFT JOIN game_ref.item_currency c ON c.item_id = i.item_id
      """;
}
