package au.com.riviana.rivianaserver.api.txn.entities;

import jakarta.persistence.Column;
import jakarta.persistence.EmbeddedId;
import jakarta.persistence.Entity;
import jakarta.persistence.Table;
import lombok.Data;

import java.time.OffsetDateTime;

@Entity
@Table(name = "character_wallet", catalog = "game_txn")
@Data
public class CharacterWallet {

  @EmbeddedId
  private CharacterWalletId id;

  @Column(name = "amount", nullable = false)
  private Long amount;

  @Column(name = "updated_utc")
  private OffsetDateTime updatedUtc;
}
