package au.com.riviana.rivianaserver.api.web.dtoModels;

import java.math.BigDecimal;
import java.time.OffsetDateTime;

public record WalletLedgerDto(
    long ledgerId,
    BigDecimal deltaBaseUnits,
    long currencyItemId,
    long amountInDenom,
    String reasonCode,
    String refId,
    OffsetDateTime createdUtc
) {
}
