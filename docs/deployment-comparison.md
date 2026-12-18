# Deployment comparison

PayLink is a modular monolith (one API container) with PostgreSQL, RabbitMQ and three biller mocks.

|                      | Local (Docker Compose)                                                | Azure Container Apps                                                         | AWS ECS on Fargate                                                       |
| -------------------- | --------------------------------------------------------------------- | ---------------------------------------------------------------------------- | ------------------------------------------------------------------------ |
| Setup effort         | Lowest. `docker compose up`, already working                          | Medium. Container registry, environment, app and database                    | Highest. Registry, cluster, task definition, service, networking         |
| PostgreSQL           | Container with a volume                                               | Azure Database for PostgreSQL                                                | Amazon RDS for PostgreSQL                                                |
| RabbitMQ             | Container                                                             | Run as a container, or swap to Azure Service Bus (MassTransit supports both) | Amazon MQ for RabbitMQ, no code change                                   |
| Rollback             | Retag the previous image and recreate the API (`scripts/rollback.sh`) | Route traffic back to the previous revision                                  | Redeploy the previous task definition, or the deployment circuit breaker |
| Scaling              | One machine, no high availability                                     | Scale rules and multiple replicas                                            | Multiple tasks behind a load balancer                                    |
| Cost                 | Free, uses our own machine                                            | Pay for use, check current pricing and student credits                       | Pay for use, check current pricing and student credits                   |
| Fit for this project | Best for grading and demos                                            | Best cloud step: closest to Compose, least new concepts                      | Most control, most configuration                                         |

## Recommendation

Keep local Compose with the deploy workflow for submission, because it is reproducible and free. If we moved to the cloud, Azure Container Apps is the smallest step from our current setup. AWS suits a team that wants managed RabbitMQ without changing the messaging code.

The module code is unchanged in all three options. Only the configuration changes: connection strings, the RabbitMQ host and the biller URLs.
