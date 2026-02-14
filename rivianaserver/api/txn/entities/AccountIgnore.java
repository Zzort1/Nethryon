package au.com.riviana.rivianaserver.api.txn.entities;

import java.time.OffsetDateTime;
import java.util.UUID;

import org.hibernate.annotations.JdbcTypeCode;
import org.hibernate.type.SqlTypes;

import jakarta.persistence.Column;
import jakarta.persistence.EmbeddedId;
import jakarta.persistence.Entity;
import jakarta.persistence.Table;
import lombok.Data;

@Entity
@Table(name = "account_ignores", catalog = "game_txn")
@Data
public class AccountIgnore {
  @EmbeddedId
  private AccountIgnoreId id;

  @JdbcTypeCode(SqlTypes.CHAR)
  @Column(name = "source_character_id", length = 36, nullable = false)
  private UUID sourceCharacterId;

  @Column(name = "created_utc")
  private OffsetDateTime createdUtc;
}
