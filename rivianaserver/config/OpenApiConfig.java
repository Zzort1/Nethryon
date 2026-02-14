package au.com.riviana.rivianaserver.config;

import io.swagger.v3.oas.models.Components;
import io.swagger.v3.oas.models.OpenAPI;
import io.swagger.v3.oas.models.info.Info;
import io.swagger.v3.oas.models.security.SecurityRequirement;
import io.swagger.v3.oas.models.security.SecurityScheme;
import io.swagger.v3.oas.models.servers.Server;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;

import java.util.List;

@Configuration
public class OpenApiConfig {

  @Bean
  public OpenAPI customOpenAPI() {
    return new OpenAPI()
        .info(new Info()
            .title("Nethryon / Riviana API")
            .version("v1")
        )
        // Define JWT bearer auth so Swagger UI shows the Authorize button
        .components(new Components().addSecuritySchemes(
            "bearerAuth",
            new SecurityScheme()
                .type(SecurityScheme.Type.HTTP)
                .scheme("bearer")
                .bearerFormat("JWT")
        ))
        // Apply globally: all operations require bearerAuth unless overridden
        .security(List.of(new SecurityRequirement().addList("bearerAuth")))
        // Tell Swagger the real external URL
        .servers(List.of(
            new Server()
                .url("https://nethryon-1.evagames.com.au")
                .description("Public HTTPS endpoint")
        ));
  }
}
