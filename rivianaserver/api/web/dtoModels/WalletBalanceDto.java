package au.com.riviana.rivianaserver.api.web.dtoModels;

/**
 * Wallet balance view for a single currency denomination.
 *
 * currencyItemId is the game_ref.items.item_id for the currency (e.g. COPPER=1).
 */
public record WalletBalanceDto(
    int sortOrder,
    long currencyItemId,
    String currencyCode,
    long amount,
    String name,
    String description,
    String iconAddress
) {
}
