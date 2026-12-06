@rem Copies a Debug build of the WCF AnnotationService to <root>\WebServices\TextDebug for a local IIS run.
@rem Usage: DeployDebug.cmd <root>
@rem The SDK-style project builds to bin\Debug\net48. There is one web.config (text encoding); the old binary-encoded
@rem BinaryDebug copy and its webBinary.config no longer exist.
@rem No .svc files: web.config activates Annotate.svc and service.svc itself (serviceActivations).
copy "bin\Debug\net48\*.dll" "%1\WebServices\TextDebug\bin"
copy "bin\Debug\net48\*.pdb" "%1\WebServices\TextDebug\bin"
copy "bin\Debug\net48\web.config" "%1\WebServices\TextDebug\web.config"
