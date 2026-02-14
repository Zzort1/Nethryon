package au.com.riviana.rivianaserver.api.txn.entities;

import java.time.OffsetDateTime;
import java.util.UUID;

import org.hibernate.annotations.UuidGenerator;

import jakarta.persistence.*;
import lombok.Getter;
import lombok.Setter;

@Entity
@Table(name = "refresh_token", indexes = {
        @Index(name = "ux_refresh_token_hash", columnList = "token_hash", unique = true),
        @Index(name = "ix_refresh_token_account", columnList = "account_id"),
        @Index(name = "ix_refresh_token_expires", columnList = "expires_utc")
})
@Getter
@Setter
public class RefreshToken {

    @Id
    @UuidGenerator
    @Column(name = "id", nullable = false, length = 36)
    private UUID id;

    @Column(name = "token_hash", nullable = false, length = 64, unique = true)
    private String tokenHash;

    @Column(name = "account_id", nullable = false, length = 36)
    private UUID accountId;

    @Column(name = "created_utc", nullable = false)
    private OffsetDateTime createdUtc;

    @Column(name = "expires_utc", nullable = false)
    private OffsetDateTime expiresUtc;

    @Column(name = "revoked_utc")
    private OffsetDateTime revokedUtc;

    @Column(name = "replaced_by_token_hash", length = 64)
    private String replacedByTokenHash;
}
