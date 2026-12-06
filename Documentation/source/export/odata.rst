
#################
OData Web Service
#################

`OData`_ is an open consistent method for querying data over the web.  Viking volumes suppport a read-only OData 4.0 interface under the ``/( volume )/OData/`` path.  

For example, the RC1 OData service is available here:
   https://websvc.codepharm.net/RC1/OData/

Every volume offered by the `export portal`_ exposes the same interface, so substituting
the volume name reaches its OData service.
    
The power of OData is allowing external clients to access annotations over the web.  OData can export either `JSON`_ or `ATOM`_ formats.  Below are examples of using OData.

#####
Excel
#####

To use OData from Excel, use `Power Query`_ (built into Excel 2016 and later as Data > Get Data; a free plugin
for Excel 2010 and 2013). The screenshots below show the Excel 2010 plugin's tab:

.. image:: Excel2010_ODataImport1.jpg
   :alt: Excel's Power Query tab with From Other Sources opened and From OData Feed highlighted.

Enter the OData URL into the prompt provided by Excel:

.. image:: Excel2010_ODataImport2.jpg
   :alt: Power Query OData Feed dialog with the OData service URL entered in the URL box.

This provides access to the raw annotation data from the database.  

######
Python
######

It is also easy to access data from Python scripts.  I have begun a `connectome analysis package`_ which uses the OData service from Python to run some common queries and build datastructures.
I plan to polish the connectome analysis package when time permits and complete the `documentation`_.  Feel free to contact the Marc Lab if you need assistance sooner.

The connectome analysis package also contains unit tests and examples which are instructive for how to access OData from Python:

   The jsonwebclient sub-package converts OData JSON responses into Python objects
   https://github.com/jamesra/py-connectome-analysis/tree/master/connectome_analysis/webclient

   Unit tests which perform simple queries 
   https://github.com/jamesra/py-connectome-analysis/blob/master/test/test_jsonwebclient/test_jsonwebclient.py

   Exporting SWC files for use in NEURON using the large connectomics analysis package.
   https://github.com/jamesra/py-connectome-analysis/blob/master/examples/CreateSWC.py


.. _ATOM: https://www.rfc-editor.org/rfc/rfc4287
.. _export portal: https://websvc.codepharm.net/Export/
.. _connectome analysis package: https://github.com/jamesra/py-connectome-analysis
.. _documentation: https://github.com/jamesra/py-connectome-analysis/wiki  
.. _JSON: http://www.json.org/
.. _OData: http://www.odata.org/
.. _Power Query: https://learn.microsoft.com/en-us/power-query/connectors/odata-feed