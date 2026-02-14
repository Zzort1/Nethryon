package au.com.riviana.rivianaserver.api.txn.repository;

import au.com.riviana.rivianaserver.api.txn.entities.WalletLedger;
import org.springframework.data.domain.Pageable;
import org.springframework.data.jpa.repository.JpaRepository;

import java.util.List;
import java.util.UUID;

public interface WalletLedgerRepository extends JpaRepository<WalletLedger, Long> {
  List<WalletLedger> findAllByCharacterIdOrderByCreatedUtcDesc(UUID characterId, Pageable pageable);
}
