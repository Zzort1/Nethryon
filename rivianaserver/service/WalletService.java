package au.com.riviana.rivianaserver.service;

import au.com.riviana.rivianaserver.api.web.dtoModels.WalletBalanceDto;
import au.com.riviana.rivianaserver.api.web.dtoModels.WalletLedgerDto;
import lombok.RequiredArgsConstructor;
import org.springframework.dao.DataAccessException;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import java.math.BigDecimal;
import java.sql.ResultSet;
import java.sql.SQLException;
import java.time.OffsetDateTime;
import java.util.List;
import java.util.UUID;

@Service
@RequiredArgsConstructor
public class WalletService {

  private final JdbcTemplate jdbc;

  /**
   * Ensure the character has wallet rows for all currencies (idempotent).
   * Call this on character creation and defensively before wallet mutations.
   */
  @Transactional
  public void ensureWalletExists(UUID characterId) {
    String charId = characterId.toString();

    // Insert missing wallet rows for this character (6 rows max)
    jdbc.update("""
        INSERT INTO game_txn.character_wallet (character_id, currency_item_id, amount)
        SELECT ?, c.item_id, 0
        FROM game_ref.item_currency c
        LEFT JOIN game_txn.character_wallet w
          ON w.character_id = ? AND w.currency_item_id = c.item_id
        WHERE w.character_id IS NULL
        """, charId, charId);
  }

  @Transactional
  public List<WalletBalanceDto> getWallet(UUID characterId) {
    ensureWalletExists(characterId);
    String charId = characterId.toString();

    return jdbc.query("""
        SELECT
          COALESCE(d.sort_order, 999) AS sort_order,
          w.currency_item_id,
          ic.currency_code,
          w.amount,
          i.name,
          i.description,
          i.icon_address
        FROM game_txn.character_wallet w
        JOIN game_ref.item_currency ic ON ic.item_id = w.currency_item_id
        JOIN game_ref.items i ON i.item_id = w.currency_item_id
        LEFT JOIN game_ref.currency_denominations d ON d.currency_item_id = w.currency_item_id
        WHERE w.character_id = ?
        ORDER BY sort_order ASC, w.currency_item_id ASC
        """, (rs, rowNum) -> mapWalletBalance(rs), charId);
  }

  @Transactional(readOnly = true)
  public List<WalletLedgerDto> getLedger(UUID characterId, int limit) {
    int safeLimit = Math.max(1, Math.min(limit, 500));
    String charId = characterId.toString();

    return jdbc.query("""
        SELECT
          ledger_id,
          delta_base_units,
          currency_item_id,
          amount_in_denom,
          reason_code,
          ref_id,
          created_utc
        FROM game_txn.wallet_ledger
        WHERE character_id = ?
        ORDER BY created_utc DESC
        LIMIT ?
        """, (rs, rowNum) -> mapLedger(rs), charId, safeLimit);
  }

  /** Add currency and automatically normalize denominations (carry-up). */
  @Transactional
  public void add(UUID characterId, long currencyItemId, long amount, String reasonCode, String refId) {
    if (amount <= 0) throw new IllegalArgumentException("amount must be > 0");
    validateReason(reasonCode);

    ensureWalletExists(characterId);

    try {
      jdbc.update(
          "CALL game_txn.sp_wallet_add(?, ?, ?, ?, ?)",
          characterId.toString(),
          currencyItemId,
          amount,
          reasonCode,
          normalizeRef(refId));
    } catch (DataAccessException e) {
      // Surface DB 'SIGNAL' errors as clearer API errors.
      throw translateWalletException(e);
    }
  }

  /** Spend currency and automatically normalize denominations (borrow-down). */
  @Transactional
  public void spend(UUID characterId, long currencyItemId, long amount, String reasonCode, String refId) {
    if (amount <= 0) throw new IllegalArgumentException("amount must be > 0");
    validateReason(reasonCode);

    ensureWalletExists(characterId);

    try {
      jdbc.update(
          "CALL game_txn.sp_wallet_spend(?, ?, ?, ?, ?)",
          characterId.toString(),
          currencyItemId,
          amount,
          reasonCode,
          normalizeRef(refId));
    } catch (DataAccessException e) {
      throw translateWalletException(e);
    }
  }

  // ===================== mappers =====================

  private WalletBalanceDto mapWalletBalance(ResultSet rs) throws SQLException {
    return new WalletBalanceDto(
        rs.getInt("sort_order"),
        rs.getLong("currency_item_id"),
        rs.getString("currency_code"),
        rs.getLong("amount"),
        rs.getString("name"),
        rs.getString("description"),
        rs.getString("icon_address"));
  }

  private WalletLedgerDto mapLedger(ResultSet rs) throws SQLException {
    BigDecimal delta = rs.getBigDecimal("delta_base_units");
    // MySQL connector may return Timestamp; OffsetDateTime mapping depends on JDBC driver.
    // Keep it simple and read as String then parse when available.
    // If your driver supports getObject(, OffsetDateTime.class), you can switch to that.
    OffsetDateTime created;
    try {
      created = rs.getObject("created_utc", OffsetDateTime.class);
    } catch (Exception ignored) {
      created = rs.getTimestamp("created_utc").toInstant().atOffset(java.time.ZoneOffset.UTC);
    }

    return new WalletLedgerDto(
        rs.getLong("ledger_id"),
        delta,
        rs.getLong("currency_item_id"),
        rs.getLong("amount_in_denom"),
        rs.getString("reason_code"),
        rs.getString("ref_id"),
        created);
  }

  // ===================== validation / error translation =====================

  private void validateReason(String reasonCode) {
    if (reasonCode == null || reasonCode.isBlank())
      throw new IllegalArgumentException("reasonCode is required");
    if (reasonCode.length() > 64)
      throw new IllegalArgumentException("reasonCode max length is 64");
  }

  private String normalizeRef(String refId) {
    if (refId == null) return null;
    String v = refId.trim();
    if (v.isEmpty()) return null;
    return v.length() > 64 ? v.substring(0, 64) : v;
  }

  private RuntimeException translateWalletException(DataAccessException e) {
    String msg = (e.getMostSpecificCause() != null ? e.getMostSpecificCause().getMessage() : e.getMessage());
    if (msg == null) msg = "Wallet operation failed";

    // Match the SIGNAL text we used in the stored procs
    if (msg.toLowerCase().contains("insufficient funds")) {
      return new WalletInsufficientFundsException("INSUFFICIENT_FUNDS");
    }
    if (msg.toLowerCase().contains("unknown currency")) {
      return new IllegalArgumentException("UNKNOWN_CURRENCY");
    }

    // Fall back to a generic bad request so callers get a clean error
    return new IllegalArgumentException(msg);
  }
}
