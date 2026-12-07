  
GO



GO



GO
ALTER ROLE [db_owner] ADD MEMBER [AD\u0490822];


GO
ALTER ROLE [db_owner] ADD MEMBER [AD\OpR-Marc-VikingIdent];


GO
ALTER ROLE [db_owner] ADD MEMBER [AD\OpR-Marc-VikingTest];


GO
ALTER ROLE [db_owner] ADD MEMBER [AD\OpR-Marc-DBBackupAcc];


GO



GO



GO



GO



GO



GO



GO
ALTER ROLE [db_ddladmin] ADD MEMBER [AD\OpR-Marc-DBBackupAcc];


GO



GO



GO
ALTER ROLE [db_datareader] ADD MEMBER [Network Service];
 

GO
ALTER ROLE [db_datareader] ADD MEMBER [MARCLABRETINADA\RobertMarc];


GO


GO
ALTER ROLE [db_datareader] ADD MEMBER [AD\OpR-MarcLab-All];


GO



GO
ALTER ROLE [db_datareader] ADD MEMBER [AD\OpR-Marc-VikingIdent];


GO
ALTER ROLE [db_datareader] ADD MEMBER [AD\OpR-Marc-VikingTest];


GO
ALTER ROLE [db_datareader] ADD MEMBER [AD\OpR-Marc-Collaborators];


GO



GO



GO



GO



GO
ALTER ROLE [db_datawriter] ADD MEMBER [Network Service];


GO



GO



GO
ALTER ROLE [db_datawriter] ADD MEMBER [AD\OpR-Marc-VikingIdent];


GO
ALTER ROLE [db_datawriter] ADD MEMBER [AD\OpR-Marc-VikingTest];


GO
ALTER ROLE [db_denydatawriter] ADD MEMBER [MARCLABRETINADA\RobertMarc];


GO
ALTER ROLE [db_denydatawriter] ADD MEMBER [AD\OpR-Marc-Collaborators];
 

GO
ALTER ROLE [db_datareader] ADD MEMBER [AD\u0705824];


GO
ALTER ROLE [db_datareader] ADD MEMBER [AD\u0795653];


GO
ALTER ROLE [db_datareader] ADD MEMBER [AD\u0980933];


GO
ALTER ROLE [db_datareader] ADD MEMBER [AD\u0750014];


GO
ALTER ROLE [db_datareader] ADD MEMBER [AD\u0449600];