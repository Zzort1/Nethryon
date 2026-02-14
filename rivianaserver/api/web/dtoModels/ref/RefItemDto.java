package au.com.riviana.rivianaserver.api.web.dtoModels.ref;

/** Full reference item definition with optional type extension payloads. */
public record RefItemDto(
    long itemId,
    String itemCode,
    String name,
    String description,

    int rarityId,
    int itemTypeId,
    Integer itemSubtypeId,

    Integer equipSlotId,
    boolean stackable,
    int maxStackSize,
    boolean consumable,
    boolean tradeable,
    boolean sellable,
    String bindType,

    int levelReq,
    int itemLevel,
    long baseValueCopper,

    String iconAddress,
    String prefabAddress,
    String modelId,

    boolean enabled,
    long version,

    WeaponExt weapon,
    ArmourExt armour,
    JewelryExt jewelry,
    TrinketExt trinket,
    CharmExt charm,
    GemExt gem,
    MaterialExt material,
    TrashExt trash,
    CurrencyExt currency
) {

  public record WeaponExt(
      String weaponHand,
      String weaponClass,
      long minDamage,
      long maxDamage,
      long attackSpeedMs,
      Double rangeMeters
  ) {
  }

  public record ArmourExt(
      String armourClass,
      long armourValue,
      Integer durabilityMax
  ) {
  }

  public record JewelryExt(
      String jewelryClass,
      int socketCount
  ) {
  }

  public record TrinketExt(
      boolean hasActiveEffect,
      Integer cooldownMs
  ) {
  }

  public record CharmExt(String charmClass) {
  }

  public record GemExt(String gemColor, int gemTier) {
  }

  public record MaterialExt(String materialClass) {
  }

  public record TrashExt(boolean vendorOnly) {
  }

  public record CurrencyExt(String currencyCode, boolean majorCurrency) {
  }
}
