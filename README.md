# Snap.Hutao.Server
胡桃的服务端

## 部署

- 应用需要 .NET 11；Dockerfile 使用 .NET 11 SDK 和 ASP.NET 运行时。
- MySQL 使用 Microting.EntityFrameworkCore.MySql 11。该提供程序的迁移锁名称包含数据库名；MySQL 数据库名超过 45 个字符时，自动迁移可能因锁名称超过 64 个字符而失败。升级前请检查数据库名并备份数据库。
