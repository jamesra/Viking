####################
IIS legacy services
####################

The WCF annotation service, OData, DataExport and the tile folders still run on Windows IIS. In the
stack registry this is ``viking-iis`` (``Engine = 'iis'``), deployed by
``deploy/Deploy-VikingIis.ps1``. Clients reach it as ``VIKING_HOSTNAME_WEBSVC``
(``websvc.<domain>``): the proxy passes port 443 through to ``VIKING_IIS_HOST:443``, so IIS presents
the shared certificate itself.

Deploy script
=============

``deploy/Deploy-VikingIis.ps1 -Action <...>`` wraps the existing scripts with paths from parameters or
from ``Run/viking-iis/viking-iis.run.env`` (``deploy/examples/example.viking-iis.run.env``):

================  ==========================================================  ====================
Action            What it does                                                Where it runs
================  ==========================================================  ====================
``Annotation``    ``Servers/AnnotationService/DeployProduction.cmd`` in       build machine
                  Viking-Net4.8: robocopy the WCF ``bin`` to
                  ``<VIKING_IIS_DEPLOY_ROOT>\Release\AnnotationService\bin``
                  (``web.config`` kept). The default action.
``Export``        ``Scripts/Deploy-ExportApplication.ps1`` for each volume    IIS host, admin
                  in ``VIKING_IIS_VOLUMES``, URL base
                  ``https://<VIKING_HOSTNAME_WEBSVC>/``.
``Certificate``   ``deploy/Install-IisCertificate.ps1`` with                  IIS host, admin
                  ``VIKING_IIS_PFX_PATH``.
``Status``        Prints the resolved settings.                               anywhere
================  ==========================================================  ====================

The wrapped scripts keep their behaviour; their paths are now parameters whose defaults are the old
values (``DeployProduction.cmd [SourceBin] [TargetBin]``).
``-WhatIf`` works on every action.

Certificate
===========

Copy ``cert.pfx`` from the web host's ``<root>/Certs/<TLS_CERT_NAME>/`` after each renewal and run::

   .\deploy\Install-IisCertificate.ps1 -PfxPath C:\certs\viking\cert.pfx -HostHeader websvc.connectomes.pitt.edu

See :doc:`tls` for the binding rules and the AnnotationService ``serviceCertificate`` serial number.

First-time IIS setup
====================

(From the former *Web Services* developer page.)

IIS must be installed with WCF and .NET 4.x support (:download:`installed roles
<../server/IIS/IISServerConfig.png>`). The AnnotationService refers to its certificate by serial
number, shown in IIS Manager under *Server Certificates*, the certificate's *Details* tab, *Serial number*.

In the AnnotationService ``web.config`` set the ``serviceCertificate`` ``findValue`` to that serial
number::

   <serviceCertificate findValue="<serial>" storeLocation="LocalMachine" x509FindType="FindBySerialNumber"/>

This is only needed when you write to your own annotation service; OData and Export can point at an
existing one.

Publish to the deployment directory:

* **Annotation Service**, built as both Release and Debug (``-Action Annotation`` copies Release).
* **ConnectomeODataV4**, Release and Debug publish profiles.
* **DataExport**, Production and Test configurations.

All volumes share one copy of the binaries: the deployment directory lives outside IIS and every
volume's applications point at it, so updating it upgrades every volume. The directory holds
``Debug`` and ``Release`` folders, each with one folder per service, and the default ``web.config``.

Per volume
----------

#. Create a folder for the volume under the site root and copy the default ``web.config`` from the
   deployment directory into it (for example ``<site root>\RC1\web.config``).

#. Create a .NET 4 application pool for the volume. When the database is on another machine, run it
   as an Active Directory account with database access. A separate pool with write permission is
   used for the annotation service in production. In the pool's *Advanced Settings* set
   *.NET CLR Version* to v4.0 and *Identity* to that account.

#. Convert the folder to an application on that pool. Add the connection strings
   *VikingApplicationServices* (ASP.NET roles/membership database) and *VikingDatabaseConnection*
   (annotation database).
#. Add one application per service: **Annotation**, **OData**, **Export**. ``-Action Export`` creates
   the Export application. A volume's test set is a sibling application named after it with ``Test``
   appended (``/RC1Test``, ``/RC2Test``), with its own **OData**, **Annotation** and **Export**
   children, normally on the Debug binaries. In *Add Application* give the alias, the volume's
   application pool and the service's folder in the deployment directory as the physical path.

#. Application settings at the volume level (inherited by the child applications), in IIS Manager's
   *Application Settings* page:

   **Shared**
      :DatabaseConnectionString: Annotation and OData connection string name, *VikingDatabaseConnection* by default.
   **Export**
      :DefaultLocationColorMapsPath, DefaultStructureColorsPath, DefaultStructureTypeColorsPath: default color mapping files.
      :EndpointURL: annotation service used by the exporter; **EndpointUsername** / **EndpointPassword**: a read-only account (*anonymous*).
      :(X/Y/Z)ScaleUnits, (X/Y/Z)ScaleValue: pixel scale and its unit (default *nm*).

Plain HTTP
==========

If Viking clients still call ``http://websvc.<domain>/...``, set ``VIKING_HTTP_UPSTREAM_WEBSVC`` in the
proxy run env (``<iis host>:80``) so port 80 is proxied instead of redirected (:doc:`proxy`).
