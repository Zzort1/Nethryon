package au.com.riviana.rivianaserver.api.web.dtoModels;

/**
 * A single slot entry in a character container (bag/equipped/etc).
 * Includes basic reference item fields for UI.
 */
public record InventoryItemDto(
    long positionId,
    long itemId,
    Long instanceId,
    long quantity,

    // Reference fields (from game_ref.items)
    String name,
    String description,
    String iconAddress,
    String prefabAddress,
    int rarityId,
    int itemTypeId,
    Integer itemSubtypeId,
    Integer equipSlotId,
    boolean stackable,
    int maxStackSize,
    boolean consumable,
    String bindType,
    int levelReq,
    int itemLevel
) {
}
