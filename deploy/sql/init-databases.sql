-- Creates one database per service. Safe to run repeatedly.
IF DB_ID(N'MiniWallet_Users') IS NULL
    CREATE DATABASE [MiniWallet_Users];
GO

IF DB_ID(N'MiniWallet_Wallet') IS NULL
    CREATE DATABASE [MiniWallet_Wallet];
GO
