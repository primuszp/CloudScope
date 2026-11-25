#include <array>
#include <algorithm>
#include <cmath>
#include <cstdint>
#include <filesystem>
#include <iomanip>
#include <iterator>
#include <stdexcept>

#include <pcl/filters/voxel_grid.h>
#include <ikd-Tree/ikd_Tree.h>
#include <omp.h>

#include "IMU_Processing.hpp"

double kdtree_incremental_time, kdtree_delete_time, match_time, solve_time;
int add_point_size, kdtree_delete_counter, effct_feat_num, feats_down_size;
bool extrinsic_est_en = false, flg_EKF_inited;
float res_last[100000];
bool point_selected_surf[100000];
float DET_RANGE = 60.0f;
const float MOV_THRESHOLD = 1.5f;
double res_mean_last, total_residual, cube_len = 200, filter_size_map_min = .5;
std::vector<BoxPointType> cub_needrm;
std::vector<PointVector> Nearest_Points;
PointCloudXYZI::Ptr feats_undistort(new PointCloudXYZI()), feats_down_body(new PointCloudXYZI());
PointCloudXYZI::Ptr feats_down_world(new PointCloudXYZI()), normvec(new PointCloudXYZI());
PointCloudXYZI::Ptr laserCloudOri(new PointCloudXYZI()), corr_normvect(new PointCloudXYZI());
KD_TREE<PointType>* map_tree;
V3F XAxisPoint_body(LIDAR_SP_LEN, 0, 0), XAxisPoint_world;
state_ikfom state_point;
vect3 pos_lid;

#include "mapping_core.hpp"

void read_state(const esekfom::esekf<state_ikfom, 12, input_ikfom>& filter)
{
    state_point = filter.get_x();
    const V3D& lever = state_point.offset_T_L_I;
    pos_lid = state_point.pos + state_point.rot * lever;
}

template<class T>
void read_record(std::istream& stream, T& record)
{
    if (!stream.read(reinterpret_cast<char*>(&record), sizeof(record)))
        throw std::runtime_error("Truncated input record");
}

void write_pose(std::ostream& trajectory, double utc)
{
    trajectory << utc;
    for (int axis = 0; axis < 3; ++axis)
        trajectory << ',' << pos_lid[axis];
    for (int axis = 0; axis < 4; ++axis)
        trajectory << ',' << state_point.rot.coeffs()[axis];
    trajectory << '\n';
}

int main(int argc, char** argv)
try
{
    if (argc != 5 && argc != 8)
        throw std::runtime_error("Usage: stonex_fast_lio scans.bin samples.imu trajectory.csv seconds [Tx Ty Tz]");
    const double duration = std::stod(argv[4]);
    V3D lever = V3D::Zero();
    if (argc == 8)
        lever = V3D(std::stod(argv[5]), std::stod(argv[6]), std::stod(argv[7]));
    if (!(std::isfinite(duration) && duration >= 0 && lever.allFinite()))
        throw std::runtime_error("Invalid duration or extrinsic translation");

    std::ifstream scans(argv[1], std::ios::binary);
    std::ifstream imu_input(argv[2], std::ios::binary);
    std::array<char, 8> signature;
    read_record(scans, signature);
    if (std::string(signature.data(), signature.size()) != "X200XYZ1" || !imu_input)
        throw std::runtime_error("Expected X200GO LiDAR and IMU exports");
    if (std::filesystem::exists(argv[3]))
        throw std::runtime_error("Trajectory output already exists");
    std::ofstream trajectory(argv[3]);
    trajectory.exceptions(std::ios::badbit | std::ios::failbit);
    trajectory << "unix_time_utc,x_m,y_m,z_m,qx,qy,qz,qw\n" << std::fixed << std::setprecision(12);

    // Join the rebuild thread before the process begins static teardown.
    auto tree = std::make_unique<KD_TREE<PointType>>();
    map_tree = tree.get();

    // The upstream constructor leaves its first-frame time/acceleration buffers
    // unset. Give the offline instance a zero-initialized lifetime.
    static ImuProcess imu;
    imu.lidar_type = AVIA;
    imu.set_extrinsic(lever, M3D::Identity());
    imu.set_acc_cov(V3D::Constant(.1));
    imu.set_gyr_cov(V3D::Constant(.1));
    imu.set_acc_bias_cov(V3D::Constant(.0001));
    imu.set_gyr_bias_cov(V3D::Constant(.0001));
    esekfom::esekf<state_ikfom, 12, input_ikfom> filter;
    std::array<double, 23> threshold;
    threshold.fill(.001);
    filter.init_dyn_share(get_f, df_dx, df_dw, h_share_model, 3, threshold.data());
    pcl::VoxelGrid<PointType> voxel;
    voxel.setLeafSize(.5f, .5f, .5f);
    std::fill_n(point_selected_surf, std::size(point_selected_surf), true);

    unsigned frames = 0, poses = 0, weak = 0, imu_gaps = 0;
    double clock = 0, first_begin = 0, previous_end = 0, last_imu = 0;
    std::array<double, 7> sample;
    read_record(imu_input, sample);
    bool have_sample = true;
    MeasureGroup measurement;
    using Return = std::array<float, 4>;
    std::vector<Return> points;
    while (scans.peek() != EOF)
    {
        double start, end;
        std::int32_t count;
        read_record(scans, start);
        read_record(scans, end);
        read_record(scans, count);
        if (!(std::isfinite(start) && std::isfinite(end) && start < end && end > previous_end && count > 1 && count < 10000000))
            throw std::runtime_error("Invalid LiDAR scan header");
        previous_end = end;
        if (!frames)
            clock = start - 1;
        if (duration && end - clock - 1 > duration + 1e-6)
            break;
        const auto payload_size = static_cast<std::streamsize>(count) * sizeof(Return);
        points.resize(count);
        if (!scans.read(reinterpret_cast<char*>(points.data()), payload_size))
            throw std::runtime_error("Truncated LiDAR scan payload");
        for (const auto& point : points)
            if (!std::all_of(point.begin(), point.end(), [](float value) { return std::isfinite(value); }))
                throw std::runtime_error("Nonfinite LiDAR point");
        std::stable_sort(points.begin(), points.end(), [](const Return& a, const Return& b) { return a[3] < b[3]; });
        const double first = points.front()[3];
        measurement.lidar_beg_time = start - clock + first;
        measurement.lidar->resize(count);
        for (int i = 0; i < count; ++i)
        {
            const auto& raw = points[i];
            PointType point{};
            point.x = raw[0];
            point.y = raw[1];
            point.z = raw[2];
            point.curvature = static_cast<float>((raw[3] - first) * 1000);
            (*measurement.lidar)[i] = point;
        }
        const double scan_end = measurement.lidar_beg_time + measurement.lidar->back().curvature / 1000.0;
        measurement.lidar_end_time = scan_end;
        measurement.imu.clear();
        // Match the upstream synchronizer. Keep the first IMU sample beyond
        // the scan for the next frame and require it as a coverage check.
        while (have_sample)
        {
            if (!std::all_of(sample.begin(), sample.end(), [](double value) { return std::isfinite(value); }) || sample[0] <= last_imu)
                throw std::runtime_error("Invalid or out-of-order IMU sample");
            if (sample[0] - clock > scan_end)
                break;
            last_imu = sample[0];
            if (sample[0] - clock >= .995)
            {
                auto message = std::make_shared<sensor_msgs::Imu>();
                message->header.stamp.time = sample[0] - clock;
                message->angular_velocity = {sample[1], sample[2], sample[3]};
                message->linear_acceleration = {sample[4], sample[5], sample[6]};
                measurement.imu.push_back(std::move(message));
            }
            have_sample = imu_input.peek() != EOF;
            if (have_sample)
                read_record(imu_input, sample);
        }
        if (!have_sample && sample[0] - clock < scan_end)
        {
            std::cerr << "IMU coverage ends before the final LiDAR frame\n";
            break;
        }
        if (++frames == 1)
        {
            first_begin = imu.first_lidar_time = measurement.lidar_beg_time;
            continue;
        }
        if (measurement.imu.empty())
        {
            ++imu_gaps;
            continue;
        }
        imu.Process(measurement, filter, feats_undistort);
        if (feats_undistort->empty())
            continue;

        read_state(filter);
        flg_EKF_inited = measurement.lidar_beg_time - first_begin >= INIT_TIME;
        lasermap_fov_segment();
        voxel.setInputCloud(feats_undistort);
        voxel.filter(*feats_down_body);
        feats_down_size = static_cast<int>(feats_down_body->size());
        if (feats_down_size < 5)
            continue;
        if (feats_down_size > std::size(point_selected_surf))
            throw std::runtime_error("Voxelized scan exceeds upstream feature capacity");
        feats_down_world->resize(feats_down_size);
        if (!tree->Root_Node)
        {
            if (feats_down_size > 5)
            {
                tree->set_downsample_param(filter_size_map_min);
                for (int i = 0; i < feats_down_size; ++i)
                    pointBodyToWorld(&(*feats_down_body)[i], &(*feats_down_world)[i]);
                tree->Build(feats_down_world->points);
            }
            continue;
        }
        normvec->resize(feats_down_size);
        Nearest_Points.resize(feats_down_size);
        double solve_time_unused = 0;
        filter.update_iterated_dyn_share_modified(LASER_POINT_COV, solve_time_unused);
        read_state(filter);
        if (!pos_lid.allFinite() || !state_point.rot.coeffs().allFinite())
            throw std::runtime_error("Nonfinite estimated pose");
        write_pose(trajectory, scan_end + clock);
        map_incremental();
        ++poses;
        if (effct_feat_num == 0)
            ++weak;
        if (poses % 500 == 0)
            std::cerr << poses << " poses at " << scan_end - 1 << " s\n";
    }
    trajectory.close();
    std::cerr << frames << " frames, " << poses << " poses, " << weak
              << " updates with zero matches, " << imu_gaps << " empty IMU intervals\n";
    return poses >= 2 ? 0 : 1;
}
catch (const std::exception& error)
{
    std::cerr << error.what() << '\n';
    return 1;
}
