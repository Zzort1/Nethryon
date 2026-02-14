package au.com.riviana.rivianaserver.api.txn.repository;

import au.com.riviana.rivianaserver.api.txn.entities.ChatAuditEvent;
import org.springframework.data.jpa.repository.JpaRepository;

public interface ChatAuditRepository extends JpaRepository<ChatAuditEvent, Long> {
}
