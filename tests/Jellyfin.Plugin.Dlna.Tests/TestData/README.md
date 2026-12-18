# Test data

Files the Play To tests serve through `FakeRenderer`.

The Sonos files are hand-written in the shape a Sonos speaker serves, with
dummy ids, serial numbers and private-range IP addresses. They are not
captures from a real speaker. To replace one with a capture from your own
speaker:

    curl http://<speaker-ip>:1400/xml/device_description.xml

Before committing a capture, replace serial numbers, MAC addresses, household
ids and RINCON ids with dummy values, and use an address like 192.168.1.50.
