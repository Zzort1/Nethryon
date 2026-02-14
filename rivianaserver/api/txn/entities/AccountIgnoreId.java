package au.com.riviana.rivianaserver.api.txn.entities;

import java.io.Serializable;
import java.util.UUID;

import org.hibernate.annotations.JdbcTypeCode;
import org.hibernate.type.SqlTypes;

import jakarta.persistence.Column;
import jakarta.persistence.Embeddable;
import lombok.AllArgsConstructor;
import lombok.Data;
import lombok.NoArgsConstructor;

@Data
@NoArgsConstructor
@AllArgsConstructor
@Embeddable
public class AccountIgnoreId implements Serializable {
  @JdbcTypeCode(SqlTypes.CHAR)
  @Column(name = "account_id", length = 36, nullable = false)
  private UUID accountId;

  @JdbcTypeCode(SqlTypes.CHAR)
  @Column(name = "ignored_account_id", length = 36, nullable = false)
  private UUID ignoredAccountId;
}
