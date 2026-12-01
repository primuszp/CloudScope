"""WGS84 <-> EOV (EPSG:23700, HD72 / GRS67, Hungarian oblique cylindrical projection).

Uses the 3-parameter HD72 -> WGS84 shift of the EPSG:23700 PROJ definition (about 1 m),
which is below the standalone GNSS error of the X200GO.
"""

import numpy as np

A67, E2_67 = 6378160.0, 0.00669460532856
A84, E2_84 = 6378137.0, 0.00669437999014
TO_WGS84 = np.array([52.17, -71.82, -14.9])
PHI0, LAM0 = np.radians(47.1443937222), np.radians(19.0485717778)
PHI0_SPHERE = np.radians(47.1)
N, K, R, M0 = 1.000719704936, 1.003110007693, 6379743.001, 0.99993
E67 = np.sqrt(E2_67)


def _ecef(lat, lon, h, a, e2):
    n = a/np.sqrt(1-e2*np.sin(lat)**2)
    return np.stack([(n+h)*np.cos(lat)*np.cos(lon), (n+h)*np.cos(lat)*np.sin(lon),
                     (n*(1-e2)+h)*np.sin(lat)], -1)


def _geodetic(xyz, a, e2):
    x, y, z = np.moveaxis(np.asarray(xyz, float), -1, 0)
    p = np.hypot(x, y)
    lat = np.arctan2(z, p*(1-e2))
    for _ in range(10):
        n = a/np.sqrt(1-e2*np.sin(lat)**2)
        h = p/np.cos(lat)-n
        lat = np.arctan2(z, p*(1-e2*n/(n+h)))
    return lat, np.arctan2(y, x), h


def _sphere(lat):
    s = np.sin(lat)
    return 2*np.arctan(K*np.tan(np.pi/4+lat/2)**N*((1-E67*s)/(1+E67*s))**(N*E67/2))-np.pi/2


def wgs84_to_eov(lat_deg, lon_deg, h=0.0):
    """Return EOV (Y easting, X northing, ellipsoidal height on GRS67)."""
    lat, lon, h = np.radians(lat_deg), np.radians(lon_deg), np.asarray(h, float)
    lat, lon, h = _geodetic(_ecef(lat, lon, h, A84, E2_84)-TO_WGS84, A67, E2_67)
    p, l = _sphere(lat), N*(lon-LAM0)
    p2 = np.arcsin(np.sin(p)*np.cos(PHI0_SPHERE)-np.cos(p)*np.sin(PHI0_SPHERE)*np.cos(l))
    l2 = np.arcsin(np.cos(p)*np.sin(l)/np.cos(p2))
    return 650000+M0*R*l2, 200000+M0*R*np.log(np.tan(np.pi/4+p2/2)), h


def eov_to_wgs84(y, x, h=0.0):
    """Inverse of wgs84_to_eov (h is the GRS67 ellipsoidal height)."""
    l2 = (np.asarray(y, float)-650000)/(M0*R)
    p2 = 2*np.arctan(np.exp((np.asarray(x, float)-200000)/(M0*R)))-np.pi/2
    p = np.arcsin(np.sin(p2)*np.cos(PHI0_SPHERE)+np.cos(p2)*np.sin(PHI0_SPHERE)*np.cos(l2))
    l = np.arcsin(np.cos(p2)*np.sin(l2)/np.cos(p))
    lon = LAM0+l/N
    lat = p
    for _ in range(20):
        s = np.sin(lat)
        lat = 2*np.arctan((np.tan(np.pi/4+p/2)/K)**(1/N)/((1-E67*s)/(1+E67*s))**(E67/2))-np.pi/2
    lat, lon, h = _geodetic(_ecef(lat, lon, np.asarray(h, float), A67, E2_67)+TO_WGS84, A84, E2_84)
    return np.degrees(lat), np.degrees(lon), h


if __name__ == "__main__":
    # The fundamental point maps to the projection origin and the Gauss sphere latitude 47.1 degrees.
    assert abs(np.degrees(_sphere(PHI0))-47.1) < 1e-7
    lat, lon, h = eov_to_wgs84(460437.283, 259839.568, 478.58)
    y, x, hh = wgs84_to_eov(lat, lon, h)
    assert abs(y-460437.283) < 1e-4 and abs(x-259839.568) < 1e-4 and abs(hh-478.58) < 1e-4
    print("EOV self-check passed", float(lat), float(lon))
