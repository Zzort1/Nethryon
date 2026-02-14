package au.com.riviana.rivianaserver.api.txn.entities;

import jakarta.persistence.*;
import lombok.Getter;
import lombok.Setter;

import java.time.OffsetDateTime;
import java.util.UUID;

@Getter
@Setter
@Entity
@Table(name = "chat_audit_events")
public class ChatAuditEvent {

  @Id
  @GeneratedValue(strategy = GenerationType.IDENTITY)
  private Long id;

  @Column(name = "account_id", nullable = false, columnDefinition = "CHAR(36)")
  private UUID accountId;

  @Column(name = "character_id", columnDefinition = "CHAR(36)")
  private UUID characterId;

  @Column(name = "character_name", length = 40)
  private String characterName;

  @Column(name = "channel", nullable = false, length = 24)
  private String channel;

  @Column(name = "scene", length = 100)
  private String scene;

  @Column(name = "message", nullable = false, length = 512)
  private String message;

  @Column(name = "sent_utc", nullable = false)
  private OffsetDateTime sentUtc;

  @Column(name = "received_utc", nullable = false, insertable = false, updatable = false)
  private OffsetDateTime receivedUtc;

  @Column(name = "target_character_id", columnDefinition = "CHAR(36)")
  private UUID targetCharacterId;

  @Column(name = "target_account_id", columnDefinition = "CHAR(36)")
  private UUID targetAccountId;

  @Column(name = "target_character_name", length = 40)
  private String targetCharacterName;
}
