package au.com.riviana.rivianaserver.api.web.dtoModels;

/** Server/SERVICE-only request to add loot into a character bag. */
public record InventoryLootRequest(
    long itemId,
    long amount,
    String reasonCode,
    String refId
) {
}
