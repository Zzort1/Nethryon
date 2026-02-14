package au.com.riviana.rivianaserver.api.txn.entities;

import jakarta.persistence.Column;
import jakarta.persistence.Embeddable;
import lombok.AllArgsConstructor;
import lombok.Data;
import lombok.NoArgsConstructor;
import org.hibernate.annotations.JdbcTypeCode;
import org.hibernate.type.SqlTypes;

import java.io.Serializable;
import java.util.UUID;

@Data
@NoArgsConstructor
@AllArgsConstructor
@Embeddable
public class CharacterWalletId implements Serializable {

  @JdbcTypeCode(SqlTypes.CHAR)
  @Column(name = "character_id", length = 36, nullable = false)
  private UUID characterId;

  @Column(name = "currency_item_id", nullable = false)
  private Long currencyItemId;
}
