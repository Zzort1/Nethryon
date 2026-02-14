package au.com.riviana.rivianaserver.api.txn.repository;

import au.com.riviana.rivianaserver.api.txn.entities.Account;

import java.util.Optional;
import java.util.UUID;

import org.springframework.data.jpa.repository.JpaRepository;

public interface AccountRepository extends JpaRepository<Account, UUID> {
  Optional<Account> findByUsernameIgnoreCase(String username);
  boolean existsByUsernameIgnoreCase(String username);
}
