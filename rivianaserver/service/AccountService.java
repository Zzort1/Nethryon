package au.com.riviana.rivianaserver.service;

import java.time.Instant;
import java.time.OffsetDateTime;
import java.util.UUID;

import org.springframework.dao.DuplicateKeyException;
import org.springframework.security.crypto.password.PasswordEncoder;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import au.com.riviana.rivianaserver.api.txn.entities.Account;
import au.com.riviana.rivianaserver.api.txn.repository.AccountRepository;
import au.com.riviana.rivianaserver.api.web.dtoModels.AccountPublic;
import au.com.riviana.rivianaserver.api.web.dtoModels.RegisterRequest;
import lombok.RequiredArgsConstructor;


@Service
@RequiredArgsConstructor
public class AccountService {
  private final AccountRepository accounts;
  private final PasswordEncoder encoder;

  @Transactional
  public AccountPublic register(RegisterRequest req) {
    String u = req.username().trim();
    if (u.length() < 3 || u.length() > 32) throw new IllegalArgumentException("Username length 3–32");
    if (accounts.existsByUsernameIgnoreCase(u)) throw new DuplicateKeyException("USERNAME_TAKEN");
    if (req.password() == null || req.password().length() < 6) throw new IllegalArgumentException("Weak password");

    var acc = new Account();
    acc.setAccountId(UUID.randomUUID());
    acc.setUsername(u);
    acc.setEmail(req.email());
    acc.setPasswordHash(encoder.encode(req.password()));
    acc.setCreatedUtc(OffsetDateTime.now());
    accounts.save(acc);

    return new AccountPublic(acc.getAccountId(), acc.getUsername());
  }
}