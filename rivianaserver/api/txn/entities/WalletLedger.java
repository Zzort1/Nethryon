package au.com.riviana.rivianaserver.api.txn.entities;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import lombok.Data;
import org.hibernate.annotations.JdbcTypeCode;
import org.hibernate.type.SqlTypes;

import java.math.BigDecimal;
import java.time.OffsetDateTime;
import java.util.UUID;

@Entity
@Table(name = "wallet_ledger", catalog = "game_txn")
@Data
public class WalletLedger {

  @Id
  @GeneratedValue(strategy = GenerationType.IDENTITY)
  @Column(name = "ledger_id")
  private Long ledgerId;

  @JdbcTypeCode(SqlTypes.CHAR)
  @Column(name = "character_id", length = 36, nullable = false)
  private UUID characterId;

  @Column(name = "delta_base_units", nullable = false)
  private BigDecimal deltaBaseUnits;

  @Column(name = "currency_item_id", nullable = false)
  private Long currencyItemId;

  @Column(name = "amount_in_denom", nullable = false)
  private Long amountInDenom;

  @Column(name = "reason_code", nullable = false, length = 64)
  private String reasonCode;

  @Column(name = "ref_id", length = 64)
  private String refId;

  @Column(name = "created_utc")
  private OffsetDateTime createdUtc;
}
