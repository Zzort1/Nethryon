package au.com.riviana.rivianaserver.api.web.dtoModels;

/**
 * Request to mutate a wallet. Amount must be positive.
 *
 * currencyItemId is the game_ref.items.item_id for the currency denomination.
 */
public record WalletMutationRequest(
    long currencyItemId,
    long amount,
    String reasonCode,
    String refId
) {
}
