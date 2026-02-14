package au.com.riviana.rivianaserver.api.txn.entities;

import java.time.OffsetDateTime;
import java.util.UUID;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import lombok.Data;

@Entity @Table(name="accounts")
@Data
public class Account {
  @Id @Column(name="account_id") private UUID accountId;
  @Column(unique = true)
  private String username;
  private String email;
  @Column(name="password_hash") private String passwordHash;
  @Column(name="created_utc") private OffsetDateTime createdUtc;
  @Column(name="last_login_utc") private OffsetDateTime lastLoginUtc;
}
